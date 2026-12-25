using System;
using System.Collections.Generic;
using FluentASM.Lsp.Protocol;
using FluentASM_IDE.Common.Services;
using FluentASM_IDE.Editing;
using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using FluentASM_IDE.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace FluentASM_IDE.Controls;

/// <summary>
/// Componente de editor independiente: contiene el <see cref="RichEditBox"/>,
/// el margen de números de línea, el overlay de sugerencias y toda la
/// mecánica de edición (resaltado, adornos, deshacer, formateo y asistencia
/// contextual).
/// </summary>
/// <remarks>
/// <para>
/// El texto completo nunca se enlaza por <c>TwoWay</c>: el control mantiene la
/// fachada imperativa <see cref="ICodeEditor"/> y publica el texto normalizado
/// en <see cref="EditorViewModel"/> mediante
/// <see cref="EditorViewModel.UpdateCurrentText"/>.
/// </para>
/// <para>
/// El control no conoce el <em>shell</em>: los comandos de edición viajan por
/// el ViewModel y los comandos de <em>shell</em> se solicitan a través de
/// <see cref="EditorViewModel.RequestShellCommand"/>.
/// </para>
/// </remarks>
public sealed partial class CodeEditorControl : UserControl
{
    /// <summary>
    /// Proporción entre el tamaño de la fuente y la altura real de una línea.
    /// Con la tipografía base (16 DIP) equivale al interlineado exacto de
    /// 16,5 pt (22 DIP).
    /// </summary>
    private const double LineHeightRatio = 1.375;

    /// <summary>
    /// Padding superior real del <see cref="RichEditBox"/>, en DIP. Forma
    /// parte del contenido y se usa para medir posiciones de texto.
    /// </summary>
    private const double EditorTopPadding = 8.0;

    public static readonly DependencyProperty ViewModelProperty =
        DependencyProperty.Register(nameof(ViewModel), typeof(EditorViewModel), typeof(CodeEditorControl),
            new PropertyMetadata(null, OnViewModelChangedStatic));

    /// <summary>ViewModel que alimenta el editor.</summary>
    public EditorViewModel? ViewModel
    {
        get => (EditorViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private readonly RichEditBoxCodeEditor _codeEditor;
    private EditorUndoHistory _undoHistory = new();
    private readonly DispatcherTimer _analysisDebounceTimer = new();
    private readonly DispatcherTimer _completionDebounceTimer = new();

    private DiagnosticAdorner? _diagnosticAdorner;
    private EditorKeyboardHandler? _keyboardHandler;
    private FormatCommandHandler? _formatHandler;
    private HoverService? _hoverService;
    private OutlineService? _outlineService;

    private ScrollViewer? _editorInternalScrollViewer;
    private CancellationTokenSource? _analysisCts;
    private CancellationTokenSource? _completionCts;
    private IReadOnlyList<HighlightToken>? _highlightTokens;
    private string _highlightedText = string.Empty;
    private string _lastNormalizedText = string.Empty;
    private string? _suppressedAutomaticCompletionText;
    private bool _lastEditKeyWasDeletion;
    private int _lastTextChangedCaretOffset = -1;
    private bool _isHighlighting;
    private bool _applyingUndo;
    private bool _applyingCompletion;
    private bool _applyingAssist;
    private bool _formatting;
    private bool _formatChordArmed;
    private bool _isDarkTheme = true;
    private bool _previewCardPending;
    private int _previewCardRetries;
    private double _requestedScrollOffset;
    private DiagnosticItem? _pendingPreviewDiagnostic;
    private PendingCloser _pendingAutoCloser;

    /// <summary>
    /// Métrica única del editor: altura real de una línea, en DIP. Se deriva
    /// del tamaño de la fuente y alimenta el interlineado del
    /// <see cref="RichEditBox"/> y el cálculo del overlay de sugerencias.
    /// </summary>
    public double EditorLineHeight { get; private set; }

    public CodeEditorControl()
    {
        InitializeComponent();

        _codeEditor = new RichEditBoxCodeEditor(EditorBox);

        UpdateEditorMetrics();

        // El RichEditBox interno marca PointerMoved/PointerExited como handled,
        // así que hay que suscribirse con handledEventsToo para recibirlos.
        EditorBox.AddHandler(
            UIElement.PointerMovedEvent,
            new PointerEventHandler(OnEditorPointerMoved),
            handledEventsToo: true);
        EditorBox.AddHandler(
            UIElement.PointerExitedEvent,
            new PointerEventHandler(OnEditorPointerExited),
            handledEventsToo: true);

        // El RichEditBox marca Backspace/Delete como atendidas; este registro
        // solo anota la naturaleza de la pulsación para no reabrir sugerencias
        // durante un borrado.
        EditorBox.AddHandler(
            UIElement.KeyDownEvent,
            new KeyEventHandler(OnEditorKeyDownForEditKind),
            handledEventsToo: true);

        InitializeTimers();

        Loaded += OnControlLoaded;
        Unloaded += OnControlUnloaded;
    }

    /// <summary>
    /// ViewModel activo del editor. Lanza si el control se usa sin ViewModel.
    /// </summary>
    private EditorViewModel Editor =>
        ViewModel ?? throw new InvalidOperationException("El ViewModel del editor no está asignado.");

    private static void OnViewModelChangedStatic(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is CodeEditorControl control)
        {
            control.AttachViewModel(e.OldValue as EditorViewModel, e.NewValue as EditorViewModel);
        }
    }

    /// <summary>
    /// Conecta o desconecta el control de su ViewModel y crea los servicios de
    /// edición que dependen de él.
    /// </summary>
    private void AttachViewModel(EditorViewModel? previous, EditorViewModel? current)
    {
        if (previous is not null)
        {
            previous.DocumentOpened -= OnDocumentOpened;
            previous.DocumentTextReplaced -= OnDocumentTextReplaced;
            previous.DocumentStateCaptureRequested -= CaptureDocumentState;
            previous.DocumentStateRestoreRequested -= RestoreDocumentState;
            previous.DiagnosticNavigationRequested -= NavigateToDiagnostic;
            previous.DiagnosticPreviewRequested -= PreviewDiagnostic;
            previous.AnalysisRequested -= ScheduleAnalysis;
            previous.FormatRequested -= OnFormatRequested;
            previous.ToggleCommentRequested -= OnToggleCommentRequested;
            previous.FormatForSaveRequested -= FormatDocumentForSave;
            previous.FormatForBuildRequested -= FormatDocumentForBuild;
            previous.RevalidateRequested -= OnRevalidationRequested;
            previous.OutlineRequested -= OnOutlineRequested;
            previous.FocusRequested -= FocusEditor;
            previous.ThemeChanged -= OnThemeChanged;
        }

        if (current is null)
        {
            _diagnosticAdorner = null;
            _keyboardHandler = null;
            _formatHandler = null;
            _hoverService = null;
            _outlineService = null;
            return;
        }

        current.DocumentOpened += OnDocumentOpened;
        current.DocumentTextReplaced += OnDocumentTextReplaced;
        current.DocumentStateCaptureRequested += CaptureDocumentState;
        current.DocumentStateRestoreRequested += RestoreDocumentState;
        current.DiagnosticNavigationRequested += NavigateToDiagnostic;
        current.DiagnosticPreviewRequested += PreviewDiagnostic;
        current.AnalysisRequested += ScheduleAnalysis;
        current.FormatRequested += OnFormatRequested;
        current.ToggleCommentRequested += OnToggleCommentRequested;
        current.FormatForSaveRequested += FormatDocumentForSave;
        current.FormatForBuildRequested += FormatDocumentForBuild;
        current.RevalidateRequested += OnRevalidationRequested;
        current.OutlineRequested += OnOutlineRequested;
        current.FocusRequested += FocusEditor;
        current.ThemeChanged += OnThemeChanged;

        _diagnosticAdorner = new DiagnosticAdorner(EditorBox, current);
        _formatHandler = new FormatCommandHandler(current);
        _keyboardHandler = new EditorKeyboardHandler(EditorBox, current, _codeEditor);
        _hoverService = new HoverService(EditorBox, current);
        _outlineService = new OutlineService(current, EditorBox);
    }

    private void InitializeTimers()
    {
        _analysisDebounceTimer.Interval = TimeSpan.FromMilliseconds(200);
        _analysisDebounceTimer.Tick += (_, _) =>
        {
            _analysisDebounceTimer.Stop();
            RunAnalysisAsync();
        };

        _completionDebounceTimer.Interval = TimeSpan.FromMilliseconds(120);
        _completionDebounceTimer.Tick += (_, _) =>
        {
            _completionDebounceTimer.Stop();
            RequestCompletionsAtCaret();
        };
    }

    private void OnControlLoaded(object sender, RoutedEventArgs e)
    {
        _diagnosticAdorner?.SetLoaded(true);

        // La paleta del resaltado se sincroniza con el tema efectivo para que
        // el primer análisis use los colores correctos.
        _isDarkTheme = ActualTheme is not ElementTheme.Light;
        AsmHighlighter.IsCurrentDark = _isDarkTheme;

        UpdateEditorMetrics();
        ConfigureEditorParagraphFormat();

        // El historial de undo propio evita que el resaltado contamine Ctrl+Z.
        EditorBox.Document.UndoLimit = 0;

        SetupScrollSync();

        // El documento puede haberse cargado antes de que el control estuviera
        // listo (por ejemplo, al abrir un proyecto desde los argumentos de
        // arranque). Se sincroniza para que ambos queden alineados.
        SynchronizeDocumentFromViewModel();
    }

    /// <summary>
    /// Vuelca en el <see cref="RichEditBox"/> el texto publicado por el
    /// ViewModel cuando aún no coincide con el contenido del editor.
    /// </summary>
    private void SynchronizeDocumentFromViewModel()
    {
        string expected = Editor.CurrentText;
        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        if (string.Equals(DocumentText.Normalize(editorText), expected, StringComparison.Ordinal))
        {
            return;
        }

        OnDocumentOpened(expected);
    }

    private void OnControlUnloaded(object sender, RoutedEventArgs e)
    {
        _diagnosticAdorner?.SetLoaded(false);
        _analysisDebounceTimer.Stop();
        _completionDebounceTimer.Stop();
        CancelPendingCompletionRequest();

        if (_editorInternalScrollViewer is not null)
        {
            _editorInternalScrollViewer.ViewChanged -= OnEditorScrollViewChanged;
        }

        _editorInternalScrollViewer = null;
    }

    #region Document lifecycle

    private void OnDocumentOpened(string sourceText)
    {
        ArgumentNullException.ThrowIfNull(sourceText);

        CancelPendingCompletionRequest();
        Editor.InvalidateCompletions();

        // La carga del documento no es una edición del usuario: evita marcarlo
        // como modificado y contaminar el historial de deshacer.
        _applyingUndo = true;
        try
        {
            EditorBox.Document.SetText(
                TextSetOptions.None,
                DocumentText.ToEditorText(sourceText));
            EditorBox.Document.Selection.SetRange(0, 0);
        }
        finally
        {
            _applyingUndo = false;
        }

        ConfigureEditorParagraphFormat();
        CaptureEditorState();
        _suppressedAutomaticCompletionText = null;
        UpdateLineCountFromDocument();
        UpdateCursorCoordinates();

        if (!Editor.HasOpenDocument)
        {
            PositionCaretAtInitialLine();
        }

        if (string.IsNullOrWhiteSpace(sourceText))
        {
            HandleEmptyDocument();
            return;
        }

        RunAnalysisAsync();
    }

    private void OnDocumentTextReplaced(string sourceText, int caretOffset)
    {        ArgumentNullException.ThrowIfNull(sourceText);

        CancelPendingCompletionRequest();
        Editor.InvalidateCompletions();
        _suppressedAutomaticCompletionText = null;
        string normalized = DocumentText.Normalize(sourceText);
        int normalizedCaret = Math.Clamp(caretOffset, 0, normalized.Length);

        _applyingUndo = true;
        try
        {
            EditorBox.Document.SetText(
                TextSetOptions.None,
                DocumentText.ToEditorText(normalized));

            EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
            int[] offsetMap = DocumentText.BuildNormalizedToEditorMap(editorText);
            int editorCaret = offsetMap[normalizedCaret];
            EditorBox.Document.Selection.SetRange(editorCaret, editorCaret);
        }
        finally
        {
            _applyingUndo = false;
        }

        // Registra el quick-fix como un paso de deshacer y actualiza el texto
        // base contra el que se comparará la siguiente pulsación de tecla.
        RecordUndoStep();

        UpdateLineCountFromDocument();
        UpdateCursorCoordinates();
        Editor.UpdateCurrentText(normalized);

        if (string.IsNullOrWhiteSpace(normalized))
        {
            HandleEmptyDocument();
        }
    }

    /// <summary>
    /// Captura el texto, la selección, el desplazamiento y el historial de
    /// deshacer del documento abierto para restaurarlos al volver a él.
    /// </summary>
    private EditorDocumentState? CaptureDocumentState()
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        text ??= string.Empty;
        string normalized = DocumentText.Normalize(text);
        int[] normalizedToEditor = DocumentText.BuildNormalizedToEditorMap(text);
        int start = Math.Clamp(
            DocumentText.ToNormalizedOffset(text, EditorBox.Document.Selection.StartPosition),
            0,
            normalizedToEditor.Length - 1);
        int end = Math.Clamp(
            DocumentText.ToNormalizedOffset(text, EditorBox.Document.Selection.EndPosition),
            0,
            normalizedToEditor.Length - 1);

        return new EditorDocumentState(
            normalized,
            start,
            end,
            _editorInternalScrollViewer?.VerticalOffset ?? Editor.ScrollOffset,
            _undoHistory,
            _lastNormalizedText);
    }

    /// <summary>
    /// Restaura la selección, el desplazamiento y el historial de deshacer de
    /// un documento ya cargado con <see cref="OnDocumentOpened"/>.
    /// </summary>
    private void RestoreDocumentState(EditorDocumentState? state)
    {
        if (state is null)
        {
            return;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        text ??= string.Empty;
        int[] normalizedToEditor = DocumentText.BuildNormalizedToEditorMap(text);
        int lastIndex = normalizedToEditor.Length - 1;
        int start = normalizedToEditor[Math.Clamp(state.SelectionStart, 0, lastIndex)];
        int end = normalizedToEditor[Math.Clamp(state.SelectionEnd, 0, lastIndex)];

        _applyingUndo = true;
        try
        {
            EditorBox.Document.Selection.SetRange(start, end);
        }
        finally
        {
            _applyingUndo = false;
        }

        _undoHistory = state.UndoHistory;
        _lastNormalizedText = state.LastNormalizedText;

        if (_editorInternalScrollViewer is not null)
        {
            _editorInternalScrollViewer.ChangeView(null, state.ScrollOffset, null, true);
            Editor.ScrollOffset = state.ScrollOffset;
        }

        UpdateCursorCoordinates();
    }

    private void ConfigureEditorParagraphFormat()
    {
        // El interlineado exacto se deriva de la métrica del editor:
        // 22 DIP ≈ 16,5 pt.
        float lineSpacingPoints = (float)(EditorLineHeight * 72.0 / 96.0);

        var para = EditorBox.Document.GetDefaultParagraphFormat();
        para.SetLineSpacing(LineSpacingRule.Exactly, lineSpacingPoints);
        para.SpaceBefore = 0;
        para.SpaceAfter = 0;

        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        if (!string.IsNullOrEmpty(text))
        {
            var allRange = EditorBox.Document.GetRange(0, text.Length);
            allRange.ParagraphFormat.SetLineSpacing(LineSpacingRule.Exactly, lineSpacingPoints);
            allRange.ParagraphFormat.SpaceBefore = 0;
            allRange.ParagraphFormat.SpaceAfter = 0;
        }
    }

    /// <summary>
    /// Recalcula las métricas del editor a partir del tamaño de la fuente.
    /// Es la única fuente de verdad de la geometría del editor.
    /// </summary>
    private void UpdateEditorMetrics()
    {
        double fontSize = EditorBox.FontSize;
        if (fontSize <= 0)
        {
            fontSize = 16.0;
        }

        EditorLineHeight = fontSize * LineHeightRatio;
    }

    /// <summary>
    /// Localiza el <see cref="ScrollViewer"/> interno del
    /// <see cref="RichEditBox"/> y engancha el seguimiento del desplazamiento.
    /// <para>
    /// El template del editor puede no estar materializado cuando se carga el
    /// control, y también puede reemplazarse al aplicar el tema. En ambos
    /// casos se conservaría una instancia muerta. Por eso la búsqueda se
    /// repite y solo se conserva el <see cref="ScrollViewer"/> que está vivo
    /// en el árbol visual.
    /// </para>
    /// </summary>
    private void SetupScrollSync()
    {
        ScrollViewer? current = FindVisualChild<ScrollViewer>(EditorBox);
        if (current is null)
        {
            EditorBox.ApplyTemplate();
            current = FindVisualChild<ScrollViewer>(EditorBox);
        }

        if (current is null || ReferenceEquals(current, _editorInternalScrollViewer))
        {
            return;
        }

        if (_editorInternalScrollViewer is not null)
        {
            _editorInternalScrollViewer.ViewChanged -= OnEditorScrollViewChanged;
        }

        _editorInternalScrollViewer = current;
        _editorInternalScrollViewer.ViewChanged += OnEditorScrollViewChanged;
    }

    /// <summary>
    /// El editor se ha desplazado: se publica el offset y se reposiciona el
    /// overlay de sugerencias.
    /// </summary>
    private void OnEditorScrollViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        ScrollViewer? scrollViewer = _editorInternalScrollViewer;
        if (scrollViewer is null)
        {
            return;
        }

        Editor.ScrollOffset = scrollViewer.VerticalOffset;
        PositionIntelliSenseOverlay();
    }

    #endregion

    #region Theme & Highlighting

    private void OnThemeChanged(bool isDark)
    {
        _isDarkTheme = isDark;
        AsmHighlighter.IsCurrentDark = isDark;

        // Se reutiliza el último análisis: solo cambian los colores.
        ApplyHighlightAndDiagnostics();
    }

    private void ApplyHighlightAndDiagnostics()
    {
        if (_highlightTokens is null)
        {
            return;
        }

        _isHighlighting = true;
        try
        {
            AsmHighlighter.Apply(EditorBox, _highlightTokens, _highlightedText);

            // El subrayado de errores se aplica siempre después del resaltado.
            _diagnosticAdorner?.ApplyFormatting();
        }
        catch
        {
            // El editor aún no está listo; se reintentará en el próximo análisis.
        }
        finally
        {
            _isHighlighting = false;
        }
    }

    #endregion

    #region Editor Events (Text, Selection, Pointer)

    private void OnEditorTextChanged(object sender, RoutedEventArgs e)
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        text ??= string.Empty;
        string normalized = DocumentText.Normalize(text);

        // El texto vigente se publica siempre: es la base del estado de
        // cambios sin guardar y del guardado, incluso durante cambios propios.
        Editor.UpdateCurrentText(normalized);

        if (string.IsNullOrWhiteSpace(normalized))
        {
            HandleEmptyDocument();
        }

        if (_isHighlighting || _applyingUndo || _applyingAssist)
        {
            return;
        }

        _diagnosticAdorner?.OnPointerExited(); // close any open flyout
        UpdateCursorCoordinates();

        // Los cambios de solo formato (resaltado, subrayados) también pueden
        // disparar TextChanged; solo se reanaliza cuando el texto cambió.
        if (string.Equals(normalized, _lastNormalizedText, StringComparison.Ordinal))
        {
            return;
        }

        // Naturaleza de la pulsación: se consume aquí para que un cambio de
        // texto posterior (pegado, IME, comando) no herede el estado anterior.
        bool deletionKey = _lastEditKeyWasDeletion;
        _lastEditKeyWasDeletion = false;
        string previousNormalized = _lastNormalizedText;

        // Capa A (autocierre, salto sobre cierre, borrado en pareja) y Capa B
        // (on-type acotado) se aplican antes de registrar el paso de deshacer:
        // la pulsación completa se deshace con un único Ctrl+Z.
        if (!_applyingCompletion && !_formatting)
        {
            normalized = ApplyContextualAssist(normalized);
            EditorBox.Document.GetText(TextGetOptions.None, out text);
            text ??= string.Empty;
            normalized = DocumentText.Normalize(text);
        }

        // Un TextChanged tardío producido por el commit debe impedir que el
        // propio texto insertado vuelva a disparar el overlay. La supresión
        // solo sigue vigente mientras el documento conserve exactamente ese
        // texto; la siguiente pulsación del usuario la cancela.
        bool suppressAutomaticCompletion =
            _suppressedAutomaticCompletionText is not null &&
            string.Equals(
                normalized,
                _suppressedAutomaticCompletionText,
                StringComparison.Ordinal);
        if (!suppressAutomaticCompletion)
        {
            _suppressedAutomaticCompletionText = null;
        }

        UpdateLineCountFromDocument();

        // Durante un commit el paso de undo se registra de forma atómica al
        // finalizar la inserción, no desde este evento intermediario.
        if (!_applyingCompletion)
        {
            RecordUndoStep();
        }

        // El estado "sin guardar" se deriva del contenido guardado para que
        // una reversión manual o un undo al baseline también lo limpien.
        Editor.UpdateCurrentText(normalized);

        // Un único debounce para diagnósticos y resaltado.
        if (string.IsNullOrWhiteSpace(normalized))
        {
            _analysisDebounceTimer.Stop();
        }
        else
        {
            ScheduleAnalysis();
        }
        if (_applyingCompletion)
        {
            return;
        }

        _completionDebounceTimer.Stop();
        CancelPendingCompletionRequest();
        Editor.CloseIntelliSense("edición sin un sustituto vigente");

        int caretOffset = GetNormalizedCaretOffset(text, normalized);
        _lastTextChangedCaretOffset = caretOffset;

        // Un borrado puro (Backspace/Delete sin insertar texto) nunca abre el
        // overlay: durante una ráfaga de borrado solo generaría peticiones que
        // la siguiente pulsación cancelaría. Reemplazar una selección por texto
        // nuevo no cuenta como borrado aunque el documento se acorte.
        bool pureDeletion = deletionKey && IsPureDeletion(previousNormalized, normalized);
        if (!suppressAutomaticCompletion &&
            !pureDeletion &&
            ShouldTriggerAutomaticCompletion(normalized, caretOffset))
        {
            ScheduleAutomaticCompletion();
        }
    }

    /// <summary>
    /// Aplica la asistencia contextual de la Capa A y el formateo <em>on-type</em>
    /// de la Capa B sobre el texto recién modificado. Devuelve el texto
    /// normalizado resultante.
    /// </summary>
    private string ApplyContextualAssist(string normalized)
    {
        string previous = _lastNormalizedText;
        if (string.Equals(previous, normalized, StringComparison.Ordinal))
        {
            return normalized;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        int caret = GetNormalizedCaretOffset(editorText, normalized);

        AssistEdit? plan = AutoPairAssist.PlanAfterTyping(previous, normalized, caret, _pendingAutoCloser);
        if (plan is null)
        {
            // Sin reacción de la Capa A el cierre pendiente deja de ser válido.
            _pendingAutoCloser = default;
            plan = AutoPairAssist.PlanAfterBackspace(previous, normalized, caret);
        }

        if (plan is not null)
        {
            ApplyAssistEdit(plan.Value);

            EditorBox.Document.GetText(TextGetOptions.None, out editorText);
            normalized = DocumentText.Normalize(editorText);
            caret = GetNormalizedCaretOffset(editorText, normalized);
        }

        // On-type de la Capa B: solo '}' y el '>' que completa '->'.
        char? trigger = DetectOnTypeTrigger(previous, normalized, caret);
        if (trigger is not null)
        {
            ApplyOnTypeFormatting(normalized, caret, trigger.Value);
            EditorBox.Document.GetText(TextGetOptions.None, out editorText);
            normalized = DocumentText.Normalize(editorText);
        }

        return normalized;
    }

    /// <summary>
    /// Aplica una edición mínima de la Capa A sobre el editor y deja el caret
    /// donde indique el plan.
    /// </summary>
    private void ApplyAssistEdit(AssistEdit edit)
    {
        bool consumesPending =
            _pendingAutoCloser.Closer != '\0' &&
            edit.Length == 1 &&
            edit.Text.Length == 0 &&
            edit.Start == _pendingAutoCloser.Offset;

        _applyingAssist = true;
        _codeEditor.BeginApply();
        try
        {
            _codeEditor.Replace(edit.Start, edit.Length, edit.Text);
            _codeEditor.SetCaret(edit.CaretOffset);
        }
        catch (Exception ex)
        {
            Editor.RecordException(ex, "CodeEditorControl.ApplyAssistEdit");
            _pendingAutoCloser = default;
        }
        finally
        {
            _codeEditor.EndApply();
            _applyingAssist = false;
        }

        _pendingAutoCloser = consumesPending
            ? default
            : AutoPairAssist.TrackPendingCloser(edit);
    }

    /// <summary>
    /// Detecta el disparador del formateo <em>on-type</em>: la llave
    /// <c>}</c> o el <c>></c> que completa <c>-></c>. Cualquier otro
    /// carácter (o un pegado) devuelve <c>null</c>.
    /// </summary>
    private static char? DetectOnTypeTrigger(string previous, string current, int caret)
    {
        if (caret <= 0 || caret > current.Length)
        {
            return null;
        }

        // La pulsación debe ser exactamente una inserción de un carácter en la
        // posición del caret (mismo criterio que la Capa A).
        if (current.Length != previous.Length + 1)
        {
            return null;
        }

        int typedOffset = caret - 1;
        if (!previous.AsSpan(0, typedOffset).SequenceEqual(current.AsSpan(0, typedOffset)) ||
            !previous.AsSpan(typedOffset).SequenceEqual(current.AsSpan(typedOffset + 1)))
        {
            return null;
        }

        char typed = current[typedOffset];
        if (typed == '}')
        {
            return '}';
        }

        if (typed == '>' && typedOffset > 0 && current[typedOffset - 1] == '-')
        {
            return '>';
        }

        return null;
    }

    private void OnEditorSelectionChanged(object sender, RoutedEventArgs e)
    {
        UpdateCursorCoordinates();

        // Una escritura puede cambiar el caret y producir SelectionChanged
        // después de TextChanged. En ese orden, el evento pertenece al texto
        // recién editado y no debe cancelar el debounce que acaba de programar
        // el autocompletado. Un movimiento explícito del caret sí invalida la
        // sesión actual.
        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        editorText ??= string.Empty;
        string normalized = DocumentText.Normalize(editorText);
        int caretOffset = GetNormalizedCaretOffset(editorText, normalized);
        bool followsTextEdit =
            _completionDebounceTimer.IsEnabled &&
            caretOffset == _lastTextChangedCaretOffset;

        bool programmaticSelection =
            _isHighlighting
            || _applyingUndo
            || _applyingAssist
            || _applyingCompletion;

        if (!_applyingCompletion && !followsTextEdit && !programmaticSelection)
        {
            _completionDebounceTimer.Stop();
            CancelPendingCompletionRequest();
            if (Editor.IsIntelliSenseOpen)
            {
                Editor.CloseIntelliSense("movimiento real del caret/selección");
            }
        }
        else if (programmaticSelection && followsTextEdit)
        {
            // El resaltado, el undo/redo, la ayuda contextual y el commit pueden
            // restaurar la selección de RichEditBox sin convertir el movimiento
            // en una acción del usuario. Conservan la sesión de completado.
        }

        // La tarjeta de diagnóstico está deshabilitada por la Decisión 0034;
        // la llamada se conserva para que la reactivación sea un solo cambio.
        _diagnosticAdorner?.ShowAtCaret();

        PositionIntelliSenseOverlay();
    }

    private void OnEditorPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        _diagnosticAdorner?.OnPointerMoved(e);
        _hoverService?.OnPointerMoved(e.GetCurrentPoint(EditorBox).Position);
    }

    private void OnEditorPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _diagnosticAdorner?.OnPointerExited();
        _hoverService?.OnPointerExited();
    }

    private void OnEditorContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        // Suprimir el menú contextual predeterminado del RichEditBox (negrita, cursiva, etc.)
        args.Handled = true;
    }

    private void OnEditorGotFocus(object sender, RoutedEventArgs e)
    {
        // Re-aplicar resaltado y diagnósticos al recuperar el foco
        ApplyHighlightAndDiagnostics();
    }

    private void OnEditorPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _diagnosticAdorner?.OnPointerEntered();
    }

    private void OnEditorPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Ctrl+Z / Ctrl+Y se atienden antes que el control para que el Undo
        // nativo (desactivado con UndoLimit = 0) no interfiera.
        if (TryHandleUndoRedo(e))
        {
            return;
        }

        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                       CoreVirtualKeyStates.Down) != 0;
        bool isShift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) &
                        CoreVirtualKeyStates.Down) != 0;
        bool isAlt = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) &
                      CoreVirtualKeyStates.Down) != 0;

        // Secuencia Ctrl+K, Ctrl+D (formatear) o Ctrl+K, Ctrl+C (comentar),
        // y la alternativa Shift+Alt+F para formatear.
        if (isCtrl && e.Key == VirtualKey.K)
        {
            e.Handled = true;
            _formatChordArmed = true;
            return;
        }

        if (_formatChordArmed)
        {
            _formatChordArmed = false;
            if (isCtrl && e.Key == VirtualKey.D)
            {
                e.Handled = true;
                OnFormatRequested();
                return;
            }

            if (isCtrl && e.Key == VirtualKey.C)
            {
                e.Handled = true;
                OnToggleCommentRequested();
                return;
            }
        }

        if (isShift && isAlt && e.Key == VirtualKey.F)
        {
            e.Handled = true;
            OnFormatRequested();
            return;
        }

        // PreviewKeyDown tiene prioridad sobre el bubbling KeyDown. Así las
        // flechas, Intro y Escape nunca se insertan en el editor mientras el
        // overlay está abierto.
        if (Editor.IsIntelliSenseOpen)
        {
            switch (e.Key)
            {
                case VirtualKey.Up:
                    IntelliSenseControl.SelectPrevious();
                    e.Handled = true;
                    return;
                case VirtualKey.Down:
                    IntelliSenseControl.SelectNext();
                    e.Handled = true;
                    return;
                case VirtualKey.Enter:
                    IntelliSenseControl.CommitSelected();
                    e.Handled = true;
                    return;
            }
        }

        if (e.Key == VirtualKey.Escape)
        {
            _completionDebounceTimer.Stop();
            CancelPendingCompletionRequest();
            if (Editor.IsIntelliSenseOpen)
            {
                Editor.CloseIntelliSense("Escape");
                e.Handled = true;
            }

            return;
        }

        if (isCtrl && e.Key == VirtualKey.Space)
        {
            e.Handled = true;

            // Ctrl+Space es una solicitud explícita también cuando ya existe un
            // overlay abierto: reinicia la sesión en vez de permitir que una
            // selección anterior sea interpretada como una tecla de navegación.
            Editor.CloseIntelliSense("Ctrl+Space: nueva solicitud explícita");
            RequestCompletionsAtCaret();
            return;
        }

        // Atajos globales del shell (Ctrl+O y Ctrl+S): se reenvían al
        // shell en vez de consumirse aquí, para que el shell siga siendo su
        // único dueño. Ctrl+Shift+O queda libre para el outline.
        if (isCtrl && !isAlt)
        {
            if (e.Key == VirtualKey.O && !isShift)
            {
                e.Handled = true;
                Editor.RequestShellCommand(ShellCommands.Open);
                return;
            }

            if (e.Key == VirtualKey.S)
            {
                e.Handled = true;
                Editor.RequestShellCommand(ShellCommands.Save);
                return;
            }
        }

        // Enter y Tab se atienden aquí (evento de túnel) para que el
        // RichEditBox no los consuma antes y se pierda la indentación.
        _keyboardHandler?.TryHandleEditingKey(e);
    }

    private void OnEditorKeyDown(object sender, KeyRoutedEventArgs e)
        => _keyboardHandler?.OnKeyDown(e);

    /// <summary>
    /// Anota si la pulsación fue un borrado. Se registra con
    /// <c>handledEventsToo</c> porque el <see cref="RichEditBox"/> marca
    /// Backspace/Delete como atendidas y el <c>KeyDown</c> del XAML no siempre
    /// las recibe. No atiende atajos: eso sigue en <see cref="OnEditorKeyDown"/>.
    /// </summary>
    private void OnEditorKeyDownForEditKind(object sender, KeyRoutedEventArgs e)
        => _lastEditKeyWasDeletion = e.Key is VirtualKey.Back or VirtualKey.Delete;

    #endregion

    #region LSP Synchronization

    /// <summary>
    /// Detiene el análisis y el completado cuando el documento queda vacío y
    /// cierra cualquier flyout de diagnóstico que siguiera abierto.
    /// </summary>
    private void HandleEmptyDocument()
    {
        _analysisDebounceTimer.Stop();
        CancelPendingCompletionRequest();
        Editor.CloseIntelliSense();
        _diagnosticAdorner?.Dismiss();
    }

    private void ScheduleAnalysis()
    {
        _analysisDebounceTimer.Stop();
        _analysisDebounceTimer.Start();
    }

    private void ScheduleAutomaticCompletion()
    {
        _completionDebounceTimer.Stop();
        _completionDebounceTimer.Start();
    }

    private bool ShouldTriggerAutomaticCompletion(string normalized, int offset)
    {
        if (offset <= 0 || offset > normalized.Length)
        {
            return false;
        }

        IReadOnlyList<char> triggers;
        try
        {
            triggers = Editor.LspServer.GetCapabilities().CompletionTriggerCharacters;
        }
        catch (Exception ex)
        {
            Editor.RecordException(ex, "CodeEditorControl.ShouldTriggerAutomaticCompletion");
            triggers = Array.Empty<char>();
        }

        char previous = normalized[offset - 1];
        if (triggers.Contains(previous))
        {
            return true;
        }

        int prefixStart = offset;
        int letters = 0;
        while (prefixStart > 0 && IsCompletionPrefixChar(normalized[prefixStart - 1]))
        {
            prefixStart--;
            if (char.IsLetter(normalized[prefixStart]))
            {
                letters++;
            }
        }

        // La heurística de dos letras pertenece a la política de edición del
        // IDE. Los caracteres concretos de sintaxis (. @ [ <) proceden del LSP.
        if (letters >= 2)
        {
            return true;
        }

        // El contexto se deduce del documento actual, no de la notificación
        // anterior de TextChanged. Así una edición coalescida como `.x`,
        // `dt.define<` o `[ab` conserva el disparador aunque RichEditBox
        // entregue una sola notificación para varios caracteres.
        if (prefixStart < offset && prefixStart > 0)
        {
            char beforePrefix = normalized[prefixStart - 1];
            if (triggers.Contains(beforePrefix))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCompletionPrefixChar(char value) =>
        char.IsLetterOrDigit(value) || value == '_';

    /// <summary>
    /// Determina si el paso de texto es un borrado puro: el documento vigente es
    /// el anterior con un tramo eliminado y ningún carácter insertado.
    /// </summary>
    private static bool IsPureDeletion(string previous, string current)
    {
        if (current.Length >= previous.Length)
        {
            return false;
        }

        var (_, removed, inserted) = DiffText(previous, current);
        return removed > 0 && inserted.Length == 0;
    }

    private async void RequestCompletionsAtCaret()
    {
        // La invocación explícita sustituye cualquier sugerencia automática
        // pendiente; un debounce posterior no debe cancelar ni reemplazar esta
        // solicitud.
        _completionDebounceTimer.Stop();
        CancelPendingCompletionRequest();

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        editorText ??= string.Empty;
        if (string.IsNullOrWhiteSpace(editorText))
        {
            Editor.CloseIntelliSense("documento vacío");
            return;
        }

        var cts = new CancellationTokenSource();
        CancellationToken requestToken = cts.Token;
        _completionCts = cts;

        UpdateCursorCoordinates();
        string requestedText = DocumentText.Normalize(editorText);
        int requestedOffset = GetNormalizedCaretOffset(editorText, requestedText);
        var (line, character) = DocumentText.ToLineCharacter(requestedText, requestedOffset);
        var requestedCaret = new Position(line, character);

        try
        {
            await Editor.RequestLspCompletionsAsync(
                requestedText,
                requestedCaret,
                openPopup: true,
                requestToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            // Un fallo inesperado del completado debe quedar trazado (FASM9999)
            // aunque no interrumpa la edición.
            Editor.RecordException(ex, "CodeEditorControl.RequestCompletionsAtCaret");
            return;
        }
        finally
        {
            if (ReferenceEquals(_completionCts, cts))
            {
                _completionCts = null;
            }

            cts.Dispose();
        }

        if (requestToken.IsCancellationRequested)
        {
            return;
        }

        // El resultado solo se presenta si el documento y el caret no cambiaron
        // mientras el LSP calculaba la lista.
        EditorBox.Document.GetText(TextGetOptions.None, out string currentEditorText);
        currentEditorText ??= string.Empty;
        string currentText = DocumentText.Normalize(currentEditorText);
        int currentOffset = GetNormalizedCaretOffset(currentEditorText, currentText);
        if (!string.Equals(currentText, requestedText, StringComparison.Ordinal) ||
            currentOffset != requestedOffset ||
            !Editor.IsCompletionCurrent(requestedCaret))
        {
            string reason = !string.Equals(currentText, requestedText, StringComparison.Ordinal)
                ? "texto cambiado mientras se calculaba IntelliSense"
                : currentOffset != requestedOffset
                    ? $"caret cambió de {requestedOffset} a {currentOffset}"
                    : "la sesión publicada dejó de ser vigente";
            Editor.SetStatusText("No se pudo abrir IntelliSense: " + reason + ".");
            Editor.RecordInfo(
                "INTELLISENSE_REQUEST_REJECTED",
                reason,
                "CodeEditorControl.RequestCompletionsAtCaret",
                $"requestedOffset={requestedOffset}; currentOffset={currentOffset}; requestedTextLength={requestedText.Length}; currentTextLength={currentText.Length}");
            Editor.InvalidateCompletions(reason);
            return;
        }

        if (Editor.IsIntelliSenseOpen)
        {
            PositionIntelliSenseOverlay();
        }
    }

    private void CancelPendingCompletionRequest()
    {
        CancellationTokenSource? cts = _completionCts;
        _completionCts = null;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async void RunAnalysisAsync()
    {
        _analysisCts?.Cancel();
        var cts = new CancellationTokenSource();
        _analysisCts = cts;

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);

        if (string.IsNullOrWhiteSpace(editorText))
        {
            HandleEmptyDocument();
            return;
        }

        DocumentAnalysisResult? result;
        try
        {
            result = await Editor.AnalyzeDocumentAsync(editorText ?? string.Empty, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Editor.RecordException(ex, "CodeEditorControl.RunAnalysisAsync");
            return;
        }

        if (result is null || cts.IsCancellationRequested)
        {
            return;
        }

        // El texto pudo cambiar mientras se analizaba: nunca se aplican spans viejos.
        EditorBox.Document.GetText(TextGetOptions.None, out string currentText);
        if (!string.Equals(DocumentText.Normalize(currentText), result.Text, StringComparison.Ordinal))
        {
            return;
        }

        _highlightTokens = result.HighlightTokens;
        _highlightedText = result.Text;

        // Primero se publican los diagnósticos de esta versión y después se
        // resalta y se reaplica el subrayado sobre el texto ya validado.
        Editor.ApplyAnalysis(result);
        ApplyHighlightAndDiagnostics();
    }

    private void OnRevalidationRequested()
    {
        Editor.SetStatusText("Documento revalidado");
        _analysisDebounceTimer.Stop();
        RunAnalysisAsync();
    }

    private void OnOutlineRequested()
    {
        if (_outlineService is not null && !_outlineService.Show())
        {
            Editor.SetStatusText("El documento no tiene símbolos.");
        }
    }

    private void FocusEditor()
    {
        EditorBox.Focus(FocusState.Programmatic);
    }

    #endregion

    #region Formatting (Capa B)

    /// <summary>
    /// Formatea el documento o las líneas tocadas por la selección actual.
    /// Lo invocan el comando <c>/format</c>, los atajos <c>Ctrl+K, Ctrl+D</c> y
    /// <c>Shift+Alt+F</c>, y el botón de la barra de estado.
    /// </summary>
    private void OnFormatRequested()
    {
        if (_formatting || _formatHandler is null)
        {
            return;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        string normalized = DocumentText.Normalize(editorText);
        int selectionStart = _codeEditor.SelectionStart;
        int selectionLength = _codeEditor.SelectionLength;

        FormatResult? result;
        string scope;
        try
        {
            if (selectionLength > 0)
            {
                result = _formatHandler.FormatSelection(normalized, selectionStart, selectionLength);
                scope = "selección";
            }
            else
            {
                result = _formatHandler.FormatDocument(normalized);
                scope = "documento";
            }
        }
        catch (Exception ex)
        {
            Editor.RecordException(ex, "CodeEditorControl.OnFormatRequested");
            Editor.SetStatusText("No se pudo formatear: el motor devolvió un error.");
            return;
        }

        if (result is null)
        {
            Editor.SetStatusText("El formateo no está disponible en esta sesión.");
            return;
        }

        ApplyFormattingResult(result, scope, recordUndoStep: true);
        EditorBox.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Formatea el documento antes de guardarlo. Si el formateo falla, el
    /// guardado continúa igualmente (el formateo nunca bloquea la escritura).
    /// </summary>
    private void FormatDocumentForSave()
    {
        if (_formatHandler is null)
        {
            return;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        string normalized = DocumentText.Normalize(editorText);

        FormatResult? result;
        try
        {
            result = _formatHandler.FormatDocument(normalized);
        }
        catch (Exception ex)
        {
            Editor.RecordException(ex, "CodeEditorControl.FormatDocumentForSave");
            Editor.RecordInfo(
                "FASM1D03",
                "Formateo al guardar falló; se guardó el documento sin cambios.",
                "CodeEditorControl.FormatOnSave");
            return;
        }

        if (result is null || result.Edits.Count == 0)
        {
            Editor.RecordInfo(
                "FASM1D03",
                "Formateo al guardar sin cambios que aplicar.",
                "CodeEditorControl.FormatOnSave");
            return;
        }

        bool applied = ApplyFormattingResult(result, "documento", recordUndoStep: true);
        Editor.RecordInfo(
            "FASM1D03",
            applied
                ? "Formateo al guardar aplicado antes de guardar."
                : "Formateo al guardar no se pudo aplicar; se guardó el documento sin cambios.",
            "CodeEditorControl.FormatOnSave");
    }

    /// <summary>
    /// Formatea el documento completo antes de compilar. A diferencia del
    /// formateo al guardar, un fallo cancela el build en lugar de continuar con
    /// un texto sin formatear.
    /// </summary>
    private bool FormatDocumentForBuild()
    {
        if (_formatting || _formatHandler is null)
        {
            Editor.SetStatusText("El formateo no está disponible en esta sesión.");
            return false;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        string normalized = DocumentText.Normalize(editorText);

        FormatResult? result;
        try
        {
            result = _formatHandler.FormatDocument(normalized);
        }
        catch (Exception ex)
        {
            Editor.RecordException(ex, "CodeEditorControl.FormatDocumentForBuild");
            Editor.SetStatusText("No se pudo formatear: el motor devolvió un error.");
            return false;
        }

        if (result is null)
        {
            Editor.SetStatusText("El formateo no está disponible en esta sesión.");
            return false;
        }

        if (result.Edits.Count == 0)
        {
            return true;
        }

        return ApplyFormattingResult(result, "documento", recordUndoStep: true);
    }

    /// <summary>
    /// Alterna el comentario <c>//</c> de la línea del caret o de las líneas
    /// cubiertas por la selección, aplicando ediciones mínimas en un único paso
    /// de deshacer.
    /// </summary>
    private void OnToggleCommentRequested()
    {
        if (_formatting)
        {
            return;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        string normalized = DocumentText.Normalize(editorText);
        CommentToggleResult result = LineCommentToggle.Toggle(
            normalized,
            _codeEditor.SelectionStart,
            _codeEditor.SelectionLength);

        if (result.Edits.Count == 0)
        {
            Editor.SetStatusText("Sin cambios de comentario: no hay líneas editables.");
            return;
        }

        if (!ApplyFormattingResult(
                new FormatResult(result.Text, result.Edits),
                result.Scope,
                recordUndoStep: true))
        {
            return;
        }

        // TextEditApplier deja el caret colapsado; restaurar un rango coherente
        // conserva la selección del bloque comentado o descomentado.
        EditorBox.Document.GetText(TextGetOptions.None, out string updatedEditorText);
        int[] map = DocumentText.BuildNormalizedToEditorMap(updatedEditorText);
        int max = Math.Max(0, result.Text.Length);
        int start = map[Math.Clamp(result.CaretStart, 0, max)];
        int end = map[Math.Clamp(result.CaretEnd, 0, max)];
        EditorBox.Document.Selection.SetRange(start, end);
    }

    /// <summary>
    /// Aplica el lote de ediciones de la Capa B sobre el editor y, si procede,
    /// lo registra como un único paso forzado de deshacer.
    /// </summary>
    private bool ApplyFormattingResult(FormatResult result, string scope, bool recordUndoStep)
    {
        if (result.Edits.Count == 0)
        {
            if (recordUndoStep)
            {
                Editor.SetStatusText($"Sin cambios de formato ({scope}).");
            }

            return false;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        string current = DocumentText.Normalize(editorText);
        int caret = GetNormalizedCaretOffset(editorText, current);
        var before = new EditorUndoState(current, caret, caret);

        _formatting = true;
        _applyingUndo = true;
        try
        {
            TextEditApplyStatus status = TextEditApplier.TryApply(
                EditorBox,
                result.Text,
                result.Edits,
                caret,
                out _,
                out string? error);

            switch (status)
            {
                case TextEditApplyStatus.Applied:
                    break;

                case TextEditApplyStatus.Stale:
                    Editor.RecordInfo(
                        "FASM1D06",
                        "Lote de ediciones descartado: la versión del documento estaba obsoleta.",
                        "CodeEditorControl.Formatting",
                        error);
                    Editor.SetStatusText("El documento cambió: no se aplicó el formateo.");
                    return false;

                default:
                    Editor.RecordInfo(
                        "FASM1D07",
                        "Fallo al aplicar TextEdit[] en el editor; el texto no se modificó.",
                        "CodeEditorControl.Formatting",
                        error);
                    Editor.SetStatusText("No se pudo aplicar el formateo; el texto no se modificó.");
                    return false;
            }
        }
        finally
        {
            _formatting = false;
            _applyingUndo = false;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string updatedEditorText);
        string updated = DocumentText.Normalize(updatedEditorText);

        if (recordUndoStep)
        {
            // Un único paso forzado: un Ctrl+Z revierte todo el lote.
            _undoHistory.Record(before, updated, DateTime.UtcNow, forceNewStep: true);
            _lastNormalizedText = updated;
            Editor.UpdateCurrentText(updated);
            UpdateLineCountFromDocument();
            UpdateCursorCoordinates();
            ScheduleAnalysis();
            Editor.SetStatusText($"Formateado ({scope}).");
        }

        return true;
    }

    /// <summary>
    /// Formateo <em>on-type</em> de la Capa B (solo <c>}</c> y el <c>></c>
    /// de <c>-></c>). No registra paso de deshacer propio: forma parte de la
    /// pulsación que ya se registra como un único paso.
    /// </summary>
    private void ApplyOnTypeFormatting(string normalized, int caret, char trigger)
    {
        if (_formatHandler is null)
        {
            return;
        }

        FormatResult? result;
        try
        {
            result = _formatHandler.FormatOnType(normalized, caret, trigger);
        }
        catch (Exception ex)
        {
            Editor.RecordException(ex, "CodeEditorControl.ApplyOnTypeFormatting");
            return;
        }

        if (result is null || result.Edits.Count == 0)
        {
            return;
        }

        ApplyFormattingResult(result, "on-type", recordUndoStep: false);
    }

    #endregion

    #region Diagnostics Navigation

    private void NavigateToDiagnostic(DiagnosticItem diagnostic)
    {
        if (!diagnostic.CanNavigate || !diagnostic.HasLocation)
        {
            return;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        int start = DocumentText.ToEditorOffset(text, diagnostic.Line - 1, diagnostic.Column - 1);
        int end = DocumentText.ToEditorOffset(text, diagnostic.EndLine - 1, diagnostic.EndColumn - 1);

        if (end <= start)
        {
            end = Math.Min(start + 1, text.Length);
        }

        EditorBox.Document.Selection.SetRange(start, end);
        EditorBox.Focus(FocusState.Programmatic);
        UpdateCursorCoordinates();

        // La selección puede desplazar el caret por su cuenta: la zona segura
        // se recalcula después para que la línea quede donde se espera.
        RevealDiagnostic(diagnostic);
    }

    /// <summary>
    /// Previsualiza un diagnóstico desde una superficie flotante: la línea se
    /// revela en la zona segura y se muestra su tarjeta de detalle, pero el
    /// editor no toma el foco (lo conserva el buscador).
    /// </summary>
    private void PreviewDiagnostic(DiagnosticItem diagnostic)
    {
        if (!diagnostic.CanNavigate || !diagnostic.HasLocation)
        {
            return;
        }

        RevealDiagnostic(diagnostic);
        ScheduleDiagnosticCard(diagnostic);
    }

    /// <summary>
    /// Muestra la tarjeta del diagnóstico una vez settled el desplazamiento:
    /// el rectángulo que la ancla se mide en coordenadas de la vista, así que
    /// abrirla antes del scroll la dejaría en el sitio anterior.
    /// </summary>
    private void ScheduleDiagnosticCard(DiagnosticItem diagnostic)
    {
        _pendingPreviewDiagnostic = diagnostic;

        if (_previewCardPending)
        {
            return;
        }

        _previewCardPending = true;

        DispatcherQueue? queue = DispatcherQueue;
        if (queue is null)
        {
            _previewCardPending = false;
            _pendingPreviewDiagnostic = null;
            _diagnosticAdorner?.ShowDiagnostic(diagnostic);
            return;
        }

        void ShowPendingCard()
        {
            DiagnosticItem? pending = _pendingPreviewDiagnostic;
            if (pending is null)
            {
                _previewCardPending = false;
                return;
            }

            if (_previewCardRetries < MaxPreviewCardRetries && !HasAppliedPreviewScroll())
            {
                // El scroll todavía no se ha materializado: se espera al
                // siguiente turno del dispatcher para anclar la tarjeta en la
                // posición definitiva.
                _previewCardRetries++;
                queue.TryEnqueue(DispatcherQueuePriority.Low, ShowPendingCard);
                return;
            }

            _previewCardPending = false;
            _previewCardRetries = 0;
            _pendingPreviewDiagnostic = null;
            _diagnosticAdorner?.ShowDiagnostic(pending);
        }

        queue.TryEnqueue(DispatcherQueuePriority.Low, ShowPendingCard);
    }

    /// <summary>
    /// Indica si el desplazamiento solicitado ya se ha aplicado al editor.
    /// </summary>
    private bool HasAppliedPreviewScroll()
    {
        ScrollViewer? scrollViewer = _editorInternalScrollViewer;
        if (scrollViewer is null)
        {
            return true;
        }

        return Math.Abs(scrollViewer.VerticalOffset - _requestedScrollOffset) <= 1.0;
    }

    #endregion

    #region Diagnostic Safe Zone

    /// <summary>
    /// Holgura entre la línea revelada y el borde de la zona segura.
    /// </summary>
    private const double SafeZoneMargin = 12.0;

    /// <summary>
    /// Tope de intentos para anclar la tarjeta de detalle cuando el scroll
    /// todavía no se ha materializado.
    /// </summary>
    private const int MaxPreviewCardRetries = 3;

    /// <summary>
    /// Altura de la banda superior del viewport del editor cubierta por una
    /// superficie flotante (el buscador causal de incidencias). Las líneas
    /// reveladas se mantienen fuera de esa banda para que no queden tapadas.
    /// </summary>
    public double ReservedTopHeight { get; set; }

    /// <summary>
    /// Altura de la banda inferior del viewport del editor cubierta por la
    /// superficie flotante.
    /// </summary>
    public double ReservedBottomHeight { get; set; }

    /// <summary>
    /// Se dispara cuando la banda reservada impide colocar la línea dentro
    /// de la zona segura: la superficie flotante debe invertir su anclaje
    /// (de arriba abajo o al revés) para descubrirla.
    /// </summary>
    public event Action<DiagnosticItem>? SafeZoneAnchorInversionRequested;

    /// <summary>
    /// Diagnóstico para el que ya se pidió invertir el anclaje de la
    /// superficie flotante. Evita pedirlo en bucle cuando la línea sigue
    /// tapada después de invertirlo (por ejemplo, si las dos bandas se solapan).
    /// </summary>
    private DiagnosticItem? _anchorInversionDiagnostic;

    /// <summary>
    /// Desplaza el documento para que la línea del diagnóstico quede dentro
    /// de la zona segura: la parte del viewport que no cubre la superficie
    /// flotante.
    /// <para>
    /// El anclaje normal sitúa la línea justo debajo del borde superior de
    /// la zona segura. Si el scroll topa con el inicio (<c>0</c>) o con el
    /// final (<c>ScrollableHeight</c>) del documento, el anclaje se invierte
    /// y la línea se ancla al borde inferior de la zona. Si la línea acaba
    /// tapada por la banda reservada, se pide invertir el anclaje de la
    /// superficie flotante para descubrirla.
    /// </para>
    /// </summary>
    public bool RevealDiagnostic(DiagnosticItem diagnostic)
    {
        if (!diagnostic.CanNavigate || !diagnostic.HasLocation)
        {
            return false;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (!TryMeasureDiagnostic(diagnostic, text, out double contentTop, out double lineHeight))
        {
            // Respaldo geométrico: el control todavía no puede medir.
            contentTop = EditorTopPadding + (diagnostic.Line - 1) * EditorLineHeight;
            lineHeight = EditorLineHeight;
        }

        ScrollViewer? scrollViewer = _editorInternalScrollViewer;
        if (scrollViewer is null)
        {
            return false;
        }

        double viewportHeight = EditorHost.ActualHeight;
        double safeTop = Math.Clamp(ReservedTopHeight, 0, viewportHeight);
        double safeBottom = Math.Clamp(viewportHeight - ReservedBottomHeight, 0, viewportHeight);

        if (safeBottom - safeTop < lineHeight + SafeZoneMargin)
        {
            // La banda reservada deja menos sitio que la propia línea: se
            // prefiere rozarla antes que taparla.
            safeTop = 0;
            safeBottom = viewportHeight;
        }

        double maxScroll = Math.Max(0, scrollViewer.ScrollableHeight);
        double current = scrollViewer.VerticalOffset;

        // Anclaje normal: la línea justo debajo del borde superior de la zona.
        double desired = contentTop - safeTop - SafeZoneMargin;
        double offset = Math.Clamp(desired, 0, maxScroll);
        if (Math.Abs(offset - desired) > 0.5)
        {
            // El scroll ha topado: se invierte el anclaje y la línea se sitúa
            // junto al borde inferior de la zona segura.
            double invertedDesired = contentTop + lineHeight - safeBottom + SafeZoneMargin;
            double inverted = Math.Clamp(invertedDesired, 0, maxScroll);
            double invertedPosition = contentTop - inverted;

            if (invertedPosition >= safeTop - 0.5 &&
                invertedPosition + lineHeight <= safeBottom + 0.5)
            {
                offset = inverted;
            }
        }

        if (Math.Abs(offset - current) > 0.5)
        {
            scrollViewer.ChangeView(null, offset, null, true);
            Editor.ScrollOffset = offset;
        }

        _requestedScrollOffset = offset;

        double position = contentTop - offset;
        double lineBottom = position + lineHeight;

        bool withinViewport = position >= -0.5 && lineBottom <= viewportHeight + 0.5;
        bool covered = IsCoveredByReservedBand(position, lineBottom, viewportHeight);

        if (covered)
        {
            // La banda reservada sigue tapando la línea: la superficie
            // flotante tiene que moverse al otro borde del viewport. Solo se
            // pide una vez por diagnóstico para no entrar en bucle cuando la
            // línea sigue tapada después de invertir el anclaje.
            if (!ReferenceEquals(_anchorInversionDiagnostic, diagnostic))
            {
                _anchorInversionDiagnostic = diagnostic;
                SafeZoneAnchorInversionRequested?.Invoke(diagnostic);
            }
        }
        else
        {
            _anchorInversionDiagnostic = null;
        }

        return withinViewport && !covered;
    }

    /// <summary>
    /// Indica si el tramo de la línea inspeccionada queda bajo la banda que
    /// reserva la superficie flotante.
    /// </summary>
    private bool IsCoveredByReservedBand(double position, double lineBottom, double viewportHeight)
    {
        if (ReservedTopHeight > 0 && position < ReservedTopHeight - 0.5 && lineBottom > 0)
        {
            return true;
        }

        double bottomStart = viewportHeight - ReservedBottomHeight;
        return ReservedBottomHeight > 0 &&
               lineBottom > bottomStart + 0.5 &&
               position < viewportHeight;
    }

    #endregion

    #region Diagnostic Measurement

    /// <summary>
    /// Opciones de medición de la posición real de un rango dentro del
    /// editor. Con <see cref="PointOptions.AllowOffClient"/> la posición se
    /// expresa en el contenido del documento, no relativa al viewport, de
    /// modo que es válida aunque el editor esté desplazado.
    /// </summary>
    private const PointOptions DiagnosticMeasurementOptions =
        PointOptions.ClientCoordinates |
        PointOptions.IncludeInset |
        PointOptions.AllowOffClient;

    /// <summary>
    /// Mide la posición vertical real de una incidencia dentro del contenido
    /// del documento.
    /// <para>
    /// El rectángulo del rango se mide sobre el propio editor y ya es
    /// independiente del desplazamiento actual, por lo que la posición es
    /// estable tanto al inicio como con el documento desplazado. Solo se suma
    /// el relleno superior, que forma parte del contenido.
    /// </para>
    /// </summary>
    private bool TryMeasureDiagnostic(
        DiagnosticItem diagnostic,
        string text,
        out double contentTop,
        out double lineHeight)
    {
        contentTop = 0;
        lineHeight = EditorLineHeight;

        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        int start = DocumentText.ToEditorOffset(text, diagnostic.Line - 1, diagnostic.Column - 1);
        int end = DocumentText.ToEditorOffset(text, diagnostic.EndLine - 1, diagnostic.EndColumn - 1);
        if (start < 0 || start >= text.Length)
        {
            return false;
        }

        // La medición se limita a la línea del diagnóstico: el rectángulo
        // debe describir una única línea para que la revelación sea estable.
        int lineEnd = FindLineEnd(text, start);
        end = Math.Min(end, lineEnd);
        if (end <= start)
        {
            end = Math.Min(start + 1, lineEnd);
        }

        if (end <= start)
        {
            // El diagnóstico apunta al final de la línea: se mide el último
            // carácter de la misma.
            start = Math.Max(0, start - 1);
            end = Math.Min(text.Length, start + 1);
        }

        if (start < 0 || end > text.Length || end <= start)
        {
            return false;
        }

        try
        {
            var range = EditorBox.Document.GetRange(start, end);
            range.GetRect(DiagnosticMeasurementOptions, out Rect rect, out _);

            if (rect.Height <= 0 || double.IsNaN(rect.Y) || double.IsInfinity(rect.Y))
            {
                return false;
            }

            GeneralTransform transform = EditorBox.TransformToVisual(EditorRootGrid);
            Point point = transform.TransformPoint(new Point(0, rect.Y));
            if (double.IsNaN(point.Y) || double.IsInfinity(point.Y))
            {
                return false;
            }

            // La posición devuelta por GetRect ya está expresada en el
            // contenido del documento, independientemente del desplazamiento
            // actual del editor. No se suma el offset: hacerlo duplicaría el
            // desplazamiento y enviaría la línea fuera del viewport. El
            // relleno superior del editor sí forma parte del contenido y se
            // suma para que la línea revelada quede exactamente donde está el
            // texto.
            contentTop = Math.Max(0, point.Y + EditorTopPadding);
            lineHeight = rect.Height;
            return true;
        }
        catch
        {
            // El control puede todavía no estar compuesto: se usará la
            // geometría calculada.
            return false;
        }
    }

    /// <summary>
    /// Devuelve el offset del final de la línea que contiene <paramref name="offset"/>,
    /// sin incluir el salto de línea.
    /// </summary>
    private static int FindLineEnd(string text, int offset)
    {
        for (int index = offset; index < text.Length; index++)
        {
            char current = text[index];
            if (current == '\r' || current == '\n')
            {
                return index;
            }
        }

        return text.Length;
    }

    #endregion

    #region Caret & Coordinates

    private void PositionCaretAtInitialLine()
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        // Line 13 (1-based): "gpr1.copy([numA])" inside main routine.
        int targetPos = DocumentText.ToEditorOffset(text, 12, 0);
        while (targetPos < text.Length && (text[targetPos] == ' ' || text[targetPos] == '\t'))
        {
            targetPos++;
        }

        int tokenEnd = targetPos;
        while (tokenEnd < text.Length && (char.IsLetterOrDigit(text[tokenEnd]) || text[tokenEnd] == '_'))
        {
            tokenEnd++;
        }

        EditorBox.Document.Selection.SetRange(targetPos, tokenEnd);
        UpdateCursorCoordinates();
    }

    private void UpdateLineCountFromDocument()
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        Editor.UpdateLineCount(DocumentText.CountLines(DocumentText.Normalize(text)));
    }

    private void UpdateCursorCoordinates()
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        string normalized = DocumentText.Normalize(text);
        int editorOffset = Math.Clamp(EditorBox.Document.Selection.StartPosition, 0, text.Length);
        int normalizedOffset = Math.Min(DocumentText.ToNormalizedOffset(text, editorOffset), normalized.Length);
        var (line, character) = DocumentText.ToLineCharacter(normalized, normalizedOffset);
        Editor.UpdateCursorPosition(line + 1, character + 1);
    }

    private void PositionIntelliSenseOverlay()
    {
        if (!Editor.IsIntelliSenseOpen)
        {
            return;
        }

        double left = 0;
        double top = 0;
        double caretTop = 0;
        bool positioned = false;

        try
        {
            EditorBox.Document.GetText(TextGetOptions.None, out string documentText);
            int caret = Math.Clamp(
                EditorBox.Document.Selection.StartPosition,
                0,
                documentText.Length);
            ITextRange caretRange = EditorBox.Document.GetRange(caret, caret);
            caretRange.GetRect(PointOptions.ClientCoordinates, out Rect rect, out int clipped);

            if (double.IsFinite(rect.X) && double.IsFinite(rect.Y) &&
                double.IsFinite(rect.Width) && double.IsFinite(rect.Height) &&
                rect.Height > 0)
            {
                GeneralTransform transform = EditorBox.TransformToVisual(EditorHost);
                Point clientPoint = transform.TransformPoint(new Point(rect.X, rect.Bottom));
                Point clientTopPoint = transform.TransformPoint(new Point(rect.X, rect.Y));
                left = clientPoint.X;
                top = clientPoint.Y;
                caretTop = clientTopPoint.Y;
                positioned = true;
            }
        }
        catch
        {
            // El control puede todavía estar compositando; se usa el fallback.
        }

        if (!positioned)
        {
            // Fallback geométrico puro: no depende de ningún elemento visual.
            // La métrica es la real del editor (padding superior de 8 DIP y
            // altura de línea de 22 DIP), por lo que el resultado es idéntico
            // al que daba antes el margen del overlay de línea activa.
            left = 16;
            top = EditorTopPadding
                + (Editor.CurrentLine - 1) * EditorLineHeight
                - Editor.ScrollOffset
                + EditorLineHeight;
        }

        if (EditorHost.ActualWidth > 0 && IntelliSenseControl.ActualWidth > 0)
        {
            double maxLeft = Math.Max(0, EditorHost.ActualWidth - IntelliSenseControl.ActualWidth - 8);
            left = Math.Clamp(left, 0, maxLeft);
        }
        else
        {
            left = Math.Max(0, left);
        }

        if (EditorHost.ActualHeight > 0)
        {
            double availableHeight = EditorHost.ActualHeight;
            double overlayHeight = IntelliSenseControl.ActualHeight;

            if (positioned &&
                overlayHeight > 0 &&
                top + overlayHeight > availableHeight - 4)
            {
                double above = caretTop - overlayHeight - 4;
                if (above >= 0)
                {
                    top = above;
                }
            }

            double maxTop = overlayHeight > 0
                ? Math.Max(0, availableHeight - overlayHeight - 4)
                : Math.Max(0, availableHeight - 40);
            top = Math.Clamp(top, 0, maxTop);
        }
        else
        {
            top = Math.Max(0, top);
        }

        IntelliSenseControl.Margin = new Thickness(left, top, 0, 0);
    }

    private void OnEditorHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // El template del RichEditBox ya está medido: es el momento fiable
        // para encontrar su ScrollViewer interno si en Loaded no existía.
        SetupScrollSync();

        PositionIntelliSenseOverlay();

        // Reaplicar resaltado y diagnósticos por si el cambio de layout los afectó.
        ApplyHighlightAndDiagnostics();
    }

    private void OnIntelliSenseSizeChanged(object sender, SizeChangedEventArgs e)
        => PositionIntelliSenseOverlay();

    #endregion

    #region IntelliSense Commit (from overlay)

    private void OnIntelliSenseItemCommitted(object? sender, CompletionItem item)
    {
        if (item is null)
        {
            ReportCompletionCommitFailure(
                "no se recibió una opción seleccionada",
                string.Empty,
                null,
                null);
            return;
        }

        EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
        editorText ??= string.Empty;
        string normalized = DocumentText.Normalize(editorText);
        int currentCaretOffset = GetNormalizedCaretOffset(editorText, normalized);
        var currentCaret = DocumentText.ToLineCharacter(normalized, currentCaretOffset);

        var commitPosition = new Position(currentCaret.Line, currentCaret.Character);

        int replaceStart;
        int replaceEnd = currentCaretOffset;
        if (item.ReplaceRange is { } range
            && DocumentText.TryGetNormalizedOffset(normalized, range.Start.Line, range.Start.Character, out int lspStart)
            && DocumentText.TryGetNormalizedOffset(normalized, range.End.Line, range.End.Character, out int lspEnd)
            && lspEnd >= lspStart
            && lspEnd == currentCaretOffset)
        {
            replaceStart = lspStart;
        }
        else
        {
            replaceStart = FindCompletionPrefixStart(normalized, currentCaretOffset);
        }

        string completionText = item.HasExplicitInsertText
            ? item.InsertText
            : item.Label;

        if (string.IsNullOrEmpty(completionText))
        {
            ReportCompletionCommitFailure(
                "la opción no tiene texto de inserción",
                normalized,
                item.ReplaceRange,
                currentCaretOffset,
                commitPosition);
            Editor.InvalidateCompletions("commit rechazado: texto vacío");
            EditorBox.Focus(FocusState.Programmatic);
            return;
        }

        if (item.InsertTextFormat is not (InsertTextFormat.PlainText or InsertTextFormat.Snippet))
        {
            ReportCompletionCommitFailure(
                "formato de inserción desconocido",
                normalized,
                item.ReplaceRange,
                currentCaretOffset,
                commitPosition);
            Editor.InvalidateCompletions("commit rechazado: formato desconocido");
            EditorBox.Focus(FocusState.Programmatic);
            return;
        }

        string indentation = GetLineIndentation(normalized, replaceStart);
        (string insertion, int insertionCaretOffset) = ApplyCompletionText(
            completionText,
            item.InsertTextFormat,
            item.CaretOffset,
            indentation);

        // Ninguna solicitud o debounce anterior puede reabrir el overlay
        // usando el texto que el propio commit acaba de insertar.
        _completionDebounceTimer.Stop();
        CancelPendingCompletionRequest();

        // El estado anterior conserva exactamente el rango sustituido para
        // que el undo devuelva también el cursor al lugar del commit.
        var undoBefore = new EditorUndoState(normalized, replaceStart, replaceEnd);
        int[] editorMap = DocumentText.BuildNormalizedToEditorMap(editorText);
        int editorStart = editorMap[replaceStart];
        int editorEnd = editorMap[replaceEnd];

        string updatedNormalized;
        _applyingCompletion = true;
        try
        {
            EditorBox.Document.Selection.SetRange(editorStart, editorEnd);
            EditorBox.Document.Selection.TypeText(insertion);

            // RichEditBox puede convertir los saltos del snippet en párrafos.
            // El caret se calcula en texto normalizado y se traduce de nuevo a
            // offsets nativos mediante el mapa actualizado.
            EditorBox.Document.GetText(TextGetOptions.None, out string updatedEditorText);
            updatedNormalized = DocumentText.Normalize(updatedEditorText);
            int normalizedCaret = Math.Clamp(
                replaceStart + insertionCaretOffset,
                0,
                updatedNormalized.Length);
            int[] updatedMap = DocumentText.BuildNormalizedToEditorMap(updatedEditorText);
            int editorCaret = updatedMap[normalizedCaret];
            EditorBox.Document.Selection.SetRange(editorCaret, editorCaret);
        }
        finally
        {
            _applyingCompletion = false;
        }

        // Cada commit es una operación atómica e independiente de la
        // agrupación normal de escritura por pulsaciones.
        if (!string.Equals(updatedNormalized, normalized, StringComparison.Ordinal))
        {
            _undoHistory.Record(
                undoBefore,
                insertion,
                DateTime.UtcNow,
                forceNewStep: true);
            _lastNormalizedText = updatedNormalized;
        }

        CancelPendingCompletionRequest();
        Editor.InvalidateCompletions();
        _suppressedAutomaticCompletionText = updatedNormalized;
        Editor.UpdateCurrentText(updatedNormalized);

        EditorBox.Focus(FocusState.Programmatic);
        UpdateCursorCoordinates();
    }

    /// <summary>
    /// Reporta un rechazo de commit con datos suficientes para reproducirlo.
    /// Cada incidencia describe el texto, el caret y el rango que quiso usar el
    /// LSP; la barra de estado conserva un mensaje corto y visible para el usuario.
    /// </summary>
    private void ReportCompletionCommitFailure(
        string reason,
        string normalizedText,
        LspRange? range,
        int? caretOffset,
        Position? caret = null)
    {
        string rangeText = range is { } lspRange
            ? $"{lspRange.Start}->{lspRange.End}"
            : "<sin rango>";
        string caretText = caret is { } position
            ? $"({position.Line},{position.Character})/offset={caretOffset}"
            : caretOffset is { } offset
                ? $"offset={offset}"
                : "<desconocido>";
        string status = $"No se pudo aplicar el completado: {reason}.";

        Editor.SetStatusText(status);
        Editor.RecordInfo(
            "INTELLISENSE_COMMIT_REJECTED",
            status,
            "CodeEditorControl.OnIntelliSenseItemCommitted",
            $"caret={caretText}; range={rangeText}; textLength={normalizedText.Length}");
    }

    /// <summary>
    /// Busca el inicio del prefijo que IntelliSense debe reemplazar cuando el
    /// LSP no entrega un rango utilizable. Conserva espacios, puntos y demás
    /// caracteres estructurales del documento y solo retrocede sobre el
    /// identificador/prefijo final.
    /// </summary>
    private static int FindCompletionPrefixStart(string text, int caretOffset)
    {
        int offset = Math.Clamp(caretOffset, 0, text.Length);
        int lineStart = text.LastIndexOf('\n', offset - 1);
        if (lineStart < 0)
        {
            lineStart = 0;
        }
        else
        {
            lineStart++;
        }

        int memberDot = text.LastIndexOf('.', offset - 1);
        int sliceColon = text.LastIndexOf(':', offset - 1);
        int separator = Math.Max(memberDot, sliceColon);
        if (separator >= lineStart)
        {
            offset = separator + 1;
        }

        while (offset > lineStart)
        {
            char previous = text[offset - 1];
            if (char.IsLetterOrDigit(previous) || previous == '_')
            {
                offset--;
                continue;
            }

            break;
        }

        return offset;
    }

    private static string GetLineIndentation(string text, int offset)
    {
        int lineStart = Math.Clamp(offset, 0, text.Length);
        while (lineStart > 0 && text[lineStart - 1] is not ('\r' or '\n'))
        {
            lineStart--;
        }

        int end = lineStart;
        while (end < text.Length && text[end] is ' ' or '\t')
        {
            end++;
        }

        return text[lineStart..end];
    }

    private int GetNormalizedCaretOffset(string editorText, string normalized)
    {
        int editorOffset = Math.Clamp(
            EditorBox.Document.Selection.StartPosition,
            0,
            editorText.Length);
        return Math.Min(
            DocumentText.ToNormalizedOffset(editorText, editorOffset),
            normalized.Length);
    }

    private static (string Insertion, int CaretOffset) ApplyCompletionText(
        string text,
        InsertTextFormat format,
        int? requestedCaretOffset,
        string indentation)
    {
        if (format == InsertTextFormat.PlainText)
        {
            int caret = Math.Clamp(
                requestedCaretOffset ?? text.Length,
                0,
                text.Length);
            return (text, caret);
        }

        int marker = text.IndexOf("$0", StringComparison.Ordinal);
        if (marker >= 0)
        {
            string before = text[..marker];
            string after = text[(marker + 2)..];
            string indentedBefore = IndentSnippetLines(before, indentation);
            string indentedAfter = IndentSnippetLines(after, indentation);
            return (indentedBefore + indentedAfter, indentedBefore.Length);
        }

        string insertion = IndentSnippetLines(text, indentation);
        int fallbackCaret = Math.Clamp(
            requestedCaretOffset ?? insertion.Length,
            0,
            insertion.Length);
        return (insertion, fallbackCaret);
    }

    private static string IndentSnippetLines(string text, string indentation)
    {
        if (!text.Contains('\n') || indentation.Length == 0)
        {
            return text;
        }

        string[] lines = text.Split('\n');
        for (int index = 1; index < lines.Length; index++)
        {
            lines[index] = indentation + lines[index];
        }

        return string.Join('\n', lines);
    }

    #endregion

    #region Undo/Redo de texto

    private void CaptureEditorState()
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        _lastNormalizedText = DocumentText.Normalize(text);
        _undoHistory.Clear();
    }

    private void RecordUndoStep()
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        string normalized = DocumentText.Normalize(text);
        if (string.Equals(normalized, _lastNormalizedText, StringComparison.Ordinal))
        {
            return;
        }

        string previous = _lastNormalizedText;
        var (prefix, removed, inserted) = DiffText(previous, normalized);

        // La selección previa se deduce del propio cambio: es el tramo que el
        // usuario reemplazó, así Ctrl+Z devuelve el cursor donde editó.
        var before = new EditorUndoState(previous, prefix, prefix + removed);
        _undoHistory.Record(before, inserted, DateTime.UtcNow);
        _lastNormalizedText = normalized;
    }

    /// <summary>
    /// Calcula el prefijo común, los caracteres eliminados y el texto insertado
    /// entre dos versiones del documento.
    /// </summary>
    private static (int Prefix, int Removed, string Inserted) DiffText(string previous, string current)
    {
        int prefix = 0;
        int maxPrefix = Math.Min(previous.Length, current.Length);
        while (prefix < maxPrefix && previous[prefix] == current[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        int maxSuffix = Math.Min(previous.Length - prefix, current.Length - prefix);
        while (suffix < maxSuffix
               && previous[previous.Length - 1 - suffix] == current[current.Length - 1 - suffix])
        {
            suffix++;
        }

        int removed = previous.Length - prefix - suffix;
        string inserted = current.Substring(prefix, current.Length - prefix - suffix);
        return (prefix, removed, inserted);
    }

    private bool TryHandleUndoRedo(KeyRoutedEventArgs e)
    {
        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                       CoreVirtualKeyStates.Down) != 0;
        if (!isCtrl)
        {
            return false;
        }

        bool isShift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) &
                        CoreVirtualKeyStates.Down) != 0;

        if (e.Key == VirtualKey.Z)
        {
            e.Handled = true;
            if (isShift)
            {
                RedoEditor();
            }
            else
            {
                UndoEditor();
            }

            return true;
        }

        if (e.Key == VirtualKey.Y)
        {
            e.Handled = true;
            RedoEditor();
            return true;
        }

        return false;
    }

    private void UndoEditor()
    {
        var target = _undoHistory.Undo(CaptureUndoState());
        if (target is not null)
        {
            CancelPendingCompletionRequest();
            Editor.InvalidateCompletions();
            _suppressedAutomaticCompletionText = null;
            ApplyUndoState(target);
        }
    }

    private void RedoEditor()
    {
        var target = _undoHistory.Redo(CaptureUndoState());
        if (target is not null)
        {
            CancelPendingCompletionRequest();
            Editor.InvalidateCompletions();
            _suppressedAutomaticCompletionText = null;
            ApplyUndoState(target);
        }
    }

    private EditorUndoState CaptureUndoState()
    {
        EditorBox.Document.GetText(TextGetOptions.None, out string text);
        var selection = EditorBox.Document.Selection;
        string normalized = DocumentText.Normalize(text);
        return new EditorUndoState(
            normalized,
            Math.Min(DocumentText.ToNormalizedOffset(text, selection.StartPosition), normalized.Length),
            Math.Min(DocumentText.ToNormalizedOffset(text, selection.EndPosition), normalized.Length));
    }

    private void ApplyUndoState(EditorUndoState state)
    {
        Editor.InvalidateCompletions();
        _applyingUndo = true;
        try
        {
            EditorBox.Document.SetText(TextSetOptions.None, DocumentText.ToEditorText(state.Text));

            // Las posiciones del historial están en offsets normalizados. El
            // editor usa \r como separador de párrafo, por lo que deben
            // traducirse con el mapa antes de fijar la selección.
            EditorBox.Document.GetText(TextGetOptions.None, out string editorText);
            int[] offsetMap = DocumentText.BuildNormalizedToEditorMap(editorText);
            int selectionStart = offsetMap[Math.Clamp(state.SelectionStart, 0, state.Text.Length)];
            int selectionEnd = offsetMap[Math.Clamp(state.SelectionEnd, 0, state.Text.Length)];
            EditorBox.Document.Selection.SetRange(selectionStart, selectionEnd);
            _lastNormalizedText = state.Text;
        }
        finally
        {
            _applyingUndo = false;
        }

        UpdateLineCountFromDocument();
        UpdateCursorCoordinates();
        Editor.UpdateCurrentText(state.Text);
        ScheduleAnalysis();
    }

    #endregion

    #region Helpers

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            var result = FindVisualChild<T>(child);
            if (result is not null)
            {
                return result;
            }
        }

        return null;
    }

    #endregion
}
