using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FluentASM.Lsp;
using FluentASM.Lsp.Diagnostics;
using FluentASM.Lsp.Protocol;
using FluentASM.Lsp.Server;
using FluentASM_IDE.Common.Services;
using FluentASM_IDE.Messages;
using FluentASM_IDE.Models;
using FluentASM_IDE.Services;
using CoreDiagnostic = FluentASM.Core.Diagnostics.Diagnostic;
using CoreDiagnosticSeverity = FluentASM.Core.Diagnostics.DiagnosticSeverity;

namespace FluentASM_IDE.ViewModels;

/// <summary>
/// Estado y comportamiento del componente de edición. Es dueño del documento
/// sincronizado con el LSP, de los diagnósticos, de las sugerencias y de las
/// coordenadas del cursor.
/// </summary>
/// <remarks>
/// <para>
/// El control <c>CodeEditorControl</c> es la vista de este ViewModel: mantiene
/// el <c>RichEditBox</c> y la fachada imperativa <c>ICodeEditor</c>, y notifica
/// aquí los cambios de texto, la selección y el desplazamiento.
/// </para>
/// <para>
/// El texto completo nunca se enlaza por <c>TwoWay</c>: el control lo publica
/// como texto normalizado mediante <see cref="UpdateCurrentText"/>.
/// </para>
/// </remarks>
public partial class EditorViewModel : UiThreadRecipient, IEditorViewModel,
    IRecipient<GoToFirstErrorDiagnosticMessage>,
    IRecipient<GoToFirstWarningDiagnosticMessage>,
    IRecipient<PaletteOpenedMessage>,
    IRecipient<PaletteClosedMessage>,
    IRecipient<ThemeChangedMessage>
{
    private readonly QuickFixService _quickFixService;
    private readonly IncidentRecorder _incidentRecorder;

    private readonly object documentGate = new();
    private readonly List<DiagnosticItem> lspDiagnostics = [];
    private readonly List<DiagnosticItem> buildDiagnostics = [];
    private int documentVersion;
    private int completionVersion;
    private int completionRequestVersion;
    private Position completionCaret;
    private string completionText = string.Empty;
    private string documentText = string.Empty;
    private CancellationTokenSource? analysisCts;
    private string? indentationUnit;
    private string savedText = string.Empty;
    private bool commandPaletteOpen;
    private bool documentIsEmpty;
    private string _documentUri = "file:///";

    /// <summary>Desplazamiento vertical del editor, en píxeles.</summary>
    [ObservableProperty]
    public partial double ScrollOffset { get; set; }

    /// <summary>Número de líneas del documento activo.</summary>
    [ObservableProperty]
    public partial int TotalLines { get; set; } = 32;

    /// <summary>Visibilidad del overlay de sugerencias.</summary>
    [ObservableProperty]
    public partial bool IsIntelliSenseOpen { get; set; }

    /// <summary>Estado contextual o <em>type-state</em> mostrado por el overlay.</summary>
    [ObservableProperty]
    public partial string CompletionContext { get; set; } = string.Empty;

    /// <summary>Sugerencia seleccionada en el overlay.</summary>
    [ObservableProperty]
    public partial CompletionItem? SelectedCompletion { get; set; }

    /// <summary>Sugerencias vigentes del LSP.</summary>
    [ObservableProperty]
    public partial ObservableCollection<CompletionItem> CompletionItems { get; set; } = [];

    /// <summary>Texto normalizado vigente del documento.</summary>
    [ObservableProperty]
    public partial string CurrentText { get; set; } = string.Empty;

    /// <summary>Línea del cursor (base 1).</summary>
    [ObservableProperty]
    public partial int CurrentLine { get; set; } = 13;

    /// <summary>Columna del cursor (base 1).</summary>
    [ObservableProperty]
    public partial int CurrentCol { get; set; } = 1;

    /// <summary>Contador de errores vigente.</summary>
    [ObservableProperty]
    public partial int DiagnosticErrorCount { get; set; }

    /// <summary>Contador de advertencias vigente.</summary>
    [ObservableProperty]
    public partial int DiagnosticWarningCount { get; set; }

    /// <summary>Indica que el documento tiene cambios sin guardar.</summary>
    [ObservableProperty]
    public partial bool IsDirty { get; set; }

    /// <summary>Servicio de lenguaje compartido por diagnósticos, resaltado, hover y símbolos.</summary>
    public ILanguageService LspServer { get; }

    /// <summary>Diagnósticos vigentes del documento.</summary>
    public ObservableCollection<DiagnosticItem> Diagnostics { get; } = [];

    /// <summary>Acciones rápidas disponibles para el diagnóstico seleccionado.</summary>
    public ObservableCollection<QuickFixAction> QuickFixActions { get; } = [];

    /// <summary>Texto fuente cargado del proyecto abierto (normalizado, <c>\n</c>).</summary>
    public string CurrentSourceText { get; private set; } = string.Empty;

    /// <summary>Ruta del archivo fuente editado; vacía si no hay proyecto abierto.</summary>
    public string SourceFilePath { get; private set; } = string.Empty;

    private bool hasOpenDocument;

    /// <summary>
    /// Indica que se ha cargado un documento real. La vista usa esta
    /// propiedad para mostrar u ocultar la superficie de edición: sin
    /// documento no hay editor ni IntelliSense.
    /// </summary>
    public bool HasOpenDocument
    {
        get => hasOpenDocument;
        private set
        {
            if (SetProperty(ref hasOpenDocument, value))
            {
                Messenger.Send(new DocumentStateChangedMessage(value));
            }
        }
    }

    /// <summary>
    /// Se dispara cuando cambian los diagnósticos para que el editor actualice
    /// los subrayados.
    /// </summary>
    public event Action? DiagnosticsChanged;

    /// <summary>Se dispara cuando el usuario pide saltar a un diagnóstico concreto.</summary>
    public event Action<DiagnosticItem>? DiagnosticNavigationRequested;

    /// <summary>
    /// Se dispara cuando el usuario pide previsualizar un diagnóstico sin
    /// cerrar la superficie flotante que lo muestra. El editor desplaza el
    /// documento para dejar la línea visible, pero no roba el foco.
    /// </summary>
    public event Action<DiagnosticItem>? DiagnosticPreviewRequested;

    /// <summary>
    /// Se dispara cuando otra operación cambió la versión del documento y
    /// conviene reprogramar el análisis.
    /// </summary>
    public event Action? AnalysisRequested;

    /// <summary>
    /// Se dispara con el texto normalizado de un documento que debe mostrarse
    /// en el editor.
    /// </summary>
    public event Action<string>? DocumentOpened;

    /// <summary>
    /// Se dispara cuando el documento se sustituye por completo (por ejemplo,
    /// al aplicar un <em>quick-fix</em>).
    /// </summary>
    /// <param name="sourceText">Texto completo normalizado.</param>
    /// <param name="caretOffset">Posición del caret en el texto normalizado.</param>
    public event Action<string, int>? DocumentTextReplaced;

    /// <summary>
    /// Solicita al control de edición el estado de vista del documento activo
    /// (selección, desplazamiento e historial de deshacer).
    /// </summary>
    public event Func<EditorDocumentState?>? DocumentStateCaptureRequested;

    /// <summary>
    /// Restaura en el control de edición el estado de vista de un documento.
    /// </summary>
    public event Action<EditorDocumentState?>? DocumentStateRestoreRequested;

    /// <summary>Se dispara cuando hay que formatear el documento o la selección.</summary>
    public event Action? FormatRequested;

    /// <summary>Se dispara cuando hay que alternar el comentario de línea.</summary>
    public event Action? ToggleCommentRequested;

    /// <summary>Se dispara cuando hay que formatear el documento antes de guardarlo.</summary>
    public event Action? FormatForSaveRequested;

    /// <summary>
    /// Se dispara cuando hay que formatear el documento completo antes de
    /// compilar. Devuelve <see langword="false"/> si el formateo no se pudo
    /// aplicar y el build debe cancelarse.
    /// </summary>
    public event Func<bool>? FormatForBuildRequested;

    /// <summary>Se dispara cuando hay que volver a validar el documento.</summary>
    public event Action? RevalidateRequested;

    /// <summary>Se dispara cuando hay que mostrar el outline de símbolos.</summary>
    public event Action? OutlineRequested;

    /// <summary>Se dispara cuando el editor debe recuperar el foco.</summary>
    public event Action? FocusRequested;

    /// <summary>Se dispara cuando cambia el tema efectivo de la aplicación.</summary>
    public event Action<bool>? ThemeChanged;

    /// <summary>
    /// Se dispara cuando el editor pide al <em>shell</em> ejecutar un comando
    /// (por ejemplo <c>/run</c>, <c>/build</c> o <c>/simbolos</c>).
    /// </summary>
    public event Action<string>? ShellCommandRequested;

    /// <summary>
    /// Crea el ViewModel del editor con las dependencias inyectadas por el
    /// contenedor de la aplicación.
    /// </summary>
    public EditorViewModel(
        ILanguageService languageService,
        QuickFixService quickFixService,
        IncidentRecorder incidentRecorder,
        IMessenger messenger)
        : base(messenger)
    {
        ArgumentNullException.ThrowIfNull(languageService);
        ArgumentNullException.ThrowIfNull(quickFixService);
        ArgumentNullException.ThrowIfNull(incidentRecorder);

        LspServer = languageService;
        _quickFixService = quickFixService;
        _incidentRecorder = incidentRecorder;

        IsActive = true;
    }

    /// <summary>
    /// URI del documento vigente en el LSP (<c>file:///...</c>).
    /// </summary>
    public string DocumentUri
    {
        get => _documentUri;
        private set
        {
            if (string.Equals(_documentUri, value, StringComparison.Ordinal))
            {
                return;
            }

            _documentUri = value;
            Messenger.Send(new DocumentUriChangedMessage(value));
        }
    }

    /// <inheritdoc />
    public IFormattingService? FormattingService => LspServer as IFormattingService;

    /// <summary>
    /// Unidad de indentación efectiva (tabulador o N espacios) resuelta por la
    /// Capa B.
    /// </summary>
    public string IndentationUnit
    {
        get
        {
            if (indentationUnit is not null)
            {
                return indentationUnit;
            }

            try
            {
                indentationUnit = FormattingService?.GetIndentUnit(DocumentUri);
            }
            catch (Exception ex)
            {
                _incidentRecorder.RecordException(ex, "EditorViewModel.IndentationUnit", DocumentUri);
                indentationUnit = null;
            }

            if (string.IsNullOrEmpty(indentationUnit))
            {
                indentationUnit = "    ";
            }

            return indentationUnit;
        }
    }

    /// <summary>
    /// Sincroniza el documento con el snapshot vigente del LSP antes de pedir
    /// un formateo <em>on-type</em> o manual.
    /// </summary>
    public void SyncDocumentForFormatting(string normalizedText)
    {
        ArgumentNullException.ThrowIfNull(normalizedText);
        UpdateDocument(normalizedText);
    }

    /// <summary>
    /// Actualiza el número de líneas del documento.
    /// </summary>
    public void UpdateLineCount(int count)
    {
        TotalLines = Math.Max(1, count);
    }

    /// <summary>Actualiza la posición del cursor y la publica en la barra de estado.</summary>
    public void UpdateCursorPosition(int line, int col)
    {
        CurrentLine = Math.Max(1, line);
        CurrentCol = Math.Max(1, col);
        Messenger.Send(new CursorPositionChangedMessage(CurrentLine, CurrentCol));
    }

    /// <summary>
    /// Publica el texto vigente del editor y recalcula el estado de cambios
    /// sin guardar.
    /// </summary>
    public void UpdateCurrentText(string normalizedText)
    {
        ArgumentNullException.ThrowIfNull(normalizedText);

        if (!string.Equals(CurrentText, normalizedText, StringComparison.Ordinal))
        {
            CurrentText = normalizedText;

            // Los rangos del build dejan de ser fiables en cuanto el texto
            // cambia. El estado de la última compilación se conserva, pero sus
            // diagnósticos no se arrastran al texto nuevo.
            if (buildDiagnostics.Count > 0)
            {
                buildDiagnostics.Clear();
                RebuildVisibleDiagnostics();
            }
        }

        UpdateDocumentEmptyState(normalizedText);
        RefreshDirtyState();
    }

    /// <summary>
    /// Marca el texto vigente como guardado: es la línea base contra la que se
    /// compara el documento para saber si hay cambios pendientes.
    /// </summary>
    public void MarkSaved(string normalizedText)
    {
        ArgumentNullException.ThrowIfNull(normalizedText);

        savedText = normalizedText;
        RefreshDirtyState();
    }

    /// <summary>
    /// Carga un documento real en el editor: actualiza el LSP, la URI y el
    /// estado de cambios sin guardar.
    /// </summary>
    public void OpenDocument(string normalizedText, string sourceFilePath)
    {
        ArgumentNullException.ThrowIfNull(normalizedText);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);

        string fullPath = Path.GetFullPath(sourceFilePath);
        SourceFilePath = fullPath;
        HasOpenDocument = true;

        DocumentUri = new Uri(fullPath).AbsoluteUri;

        // El motor de formateo resuelve .editorconfig desde la ruta real.
        if (LspServer is FluentLanguageServer languageServer)
        {
            languageServer.DocumentFilePath = fullPath;
        }

        indentationUnit = null;

        lock (documentGate)
        {
            documentText = normalizedText;
            documentVersion++;
            LspServer.OpenDocument(DocumentUri, normalizedText, documentVersion);
        }

        CurrentSourceText = normalizedText;
        savedText = normalizedText;
        CurrentText = normalizedText;
        UpdateDocumentEmptyState(normalizedText);
        RefreshDirtyState(force: true);

        DocumentOpened?.Invoke(normalizedText);
    }

    /// <summary>
    /// Captura el estado de vista del documento activo para poder restaurarlo
    /// al volver a él. Devuelve <see langword="null"/> si no hay editor suscrito.
    /// </summary>
    public EditorDocumentState? CaptureDocumentState() =>
        DocumentStateCaptureRequested?.Invoke();

    /// <summary>
    /// Restaura la selección, el desplazamiento y el historial de deshacer del
    /// documento activo. Debe llamarse después de <see cref="OpenDocument"/>.
    /// </summary>
    /// <param name="state">Estado capturado previamente, o <see langword="null"/>.</param>
    public void RestoreDocumentState(EditorDocumentState? state) =>
        DocumentStateRestoreRequested?.Invoke(state);

    /// <summary>Solicita el formateo del documento o de la selección.</summary>
    public void RequestFormat() => FormatRequested?.Invoke();

    /// <summary>Solicita comentar o descomentar la línea o selección actual.</summary>
    public void RequestToggleComment() => ToggleCommentRequested?.Invoke();

    /// <summary>Solicita el formateo del documento antes de guardarlo.</summary>
    public void RequestFormatForSave() => FormatForSaveRequested?.Invoke();

    /// <summary>
    /// Solicita el formateo del documento completo antes de compilar. Si no hay
    /// ningún editor suscrito o el formateo falla, devuelve <see langword="false"/>.
    /// </summary>
    public bool RequestFormatForBuild() => FormatForBuildRequested?.Invoke() ?? false;

    /// <summary>Solicita una nueva validación del documento.</summary>
    public void RequestRevalidate() => RevalidateRequested?.Invoke();

    /// <summary>Solicita el outline de símbolos del documento.</summary>
    public void RequestOutline() => OutlineRequested?.Invoke();

    /// <summary>Solicita que el editor recupere el foco.</summary>
    public void RequestFocus() => FocusRequested?.Invoke();

    /// <summary>
    /// Pide al <em>shell</em> que ejecute un comando de la paleta (por ejemplo
    /// <c>/run</c>, <c>/build</c> o <c>/simbolos</c>).
    /// </summary>
    public void RequestShellCommand(string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ShellCommandRequested?.Invoke(command);
    }

    /// <summary>Navega al primer error del documento.</summary>
    [RelayCommand]
    public void GoToFirstErrorDiagnostic()
    {
        DiagnosticItem? diagnostic = FirstErrorDiagnostic;
        if (diagnostic is not null)
        {
            GoToDiagnostic(diagnostic);
        }
    }

    /// <summary>Navega a la primera advertencia del documento.</summary>
    [RelayCommand]
    public void GoToFirstWarningDiagnostic()
    {
        DiagnosticItem? diagnostic = FirstWarningDiagnostic;
        if (diagnostic is not null)
        {
            GoToDiagnostic(diagnostic);
        }
    }

    /// <summary>
    /// Navega a un diagnóstico concreto. Solo actúa cuando el diagnóstico
    /// tiene una ubicación utilizable en el documento activo; los de otro
    /// archivo se muestran sin saltar a una posición incorrecta.
    /// </summary>
    public void GoToDiagnostic(DiagnosticItem diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);

        if (!diagnostic.CanNavigate || !diagnostic.HasLocation)
        {
            return;
        }

        DiagnosticNavigationRequested?.Invoke(diagnostic);
    }

    /// <summary>
    /// Previsualiza un diagnóstico: el editor desplaza el documento para dejar
    /// la línea dentro de la zona segura (la parte no cubierta por la
    /// superficie flotante), sin seleccionar el rango ni robar el foco al
    /// buscador.
    /// </summary>
    public void PreviewDiagnostic(DiagnosticItem diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);

        if (!diagnostic.CanNavigate || !diagnostic.HasLocation)
        {
            return;
        }

        DiagnosticPreviewRequested?.Invoke(diagnostic);
    }

    /// <summary>Cierra el overlay de sugerencias e invalida la sesión.</summary>
    [RelayCommand]
    public void CloseIntelliSense() =>
        CloseIntelliSense("usuario o superficie");

    /// <summary>Cierra el overlay dejando un motivo observable para diagnósticos.</summary>
    public void CloseIntelliSense(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        InvalidateCompletions(reason);
    }

    /// <summary>
    /// Invalida por completo la sesión de completado: suggestions, selección,
    /// contexto, versión y caret.
    /// </summary>
    public void InvalidateCompletions() =>
        InvalidateCompletions("solicitud o cambio de contexto");

    /// <summary>
    /// Invalida la sesión y conserva el motivo durante el ciclo de edición.
    /// Los cambios programáticos del editor pueden invalidar sin que el usuario
    /// haya movido el texto o el caret; el motivo evita que el fallo sea mudo.
    /// </summary>
    public void InvalidateCompletions(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        if (IsIntelliSenseOpen)
        {
            RecordInfo(
                "INTELLISENSE_SESSION_CLOSED",
                $"Sesión de IntelliSense cerrada: {reason}.",
                "EditorViewModel.InvalidateCompletions",
                $"caret={completionCaret}; texto={completionText.Length} chars");
        }

        Interlocked.Increment(ref completionRequestVersion);
        Volatile.Write(ref completionVersion, 0);
        completionCaret = default;
        completionText = string.Empty;
        CompletionContext = string.Empty;
        SelectedCompletion = null;
        CompletionItems = [];
        IsIntelliSenseOpen = false;
    }

    /// <summary>Selecciona una sugerencia del overlay.</summary>
    [RelayCommand]
    public void SelectCompletion(CompletionItem? item)
    {
        if (item is null)
        {
            return;
        }

        foreach (CompletionItem candidate in CompletionItems)
        {
            candidate.IsSelected = candidate == item;
        }

        SelectedCompletion = item;
    }

    /// <summary>
    /// Aplica el tema a las sugerencias y a los pinceles derivados.
    /// </summary>
    public void UpdateTheme(bool isDark)
    {
        CompletionItem.IsDarkTheme = isDark;

        foreach (CompletionItem item in CompletionItems)
        {
            item.RefreshTheme();
        }

        ThemeChanged?.Invoke(isDark);
    }

    /// <summary>
    /// Sincroniza el documento con una versión incremental y espera el análisis
    /// vigente. Si llega una versión más reciente, cancela esta y devuelve
    /// <c>null</c> para que la vista no aplique resultados obsoletos.
    /// </summary>
    public async Task<DocumentAnalysisResult?> AnalyzeDocumentAsync(
        string sourceCode,
        CancellationToken cancellationToken = default)
    {
        string normalized = DocumentText.Normalize(sourceCode);
        int version = UpdateDocument(normalized);

        // Un documento vacío no se analiza: el LSP no debe producir un
        // FASM1101 artificial ni abrir flyouts sobre un editor sin código.
        if (string.IsNullOrWhiteSpace(normalized))
        {
            CancelPendingAnalysis();
            UpdateDocumentEmptyState(normalized);
            return null;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        CancellationTokenSource? previous;
        lock (documentGate)
        {
            previous = analysisCts;
            analysisCts = cts;
        }

        // La versión anterior puede haberse completado y liberado su CTS; la
        // cancelación es best-effort y nunca debe romper el análisis vigente.
        try
        {
            previous?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        CancellationToken token = cts.Token;

        try
        {
            var snapshot = await Task.Run(
                () => LspServer.GetSnapshot(DocumentUri, token),
                token).ConfigureAwait(true);

            if (snapshot is null
                || token.IsCancellationRequested
                || version != Volatile.Read(ref documentVersion))
            {
                return null;
            }

            return new DocumentAnalysisResult(version, normalized, snapshot.Diagnostics, snapshot.HighlightTokens);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            lock (documentGate)
            {
                if (ReferenceEquals(analysisCts, cts))
                {
                    analysisCts = null;
                }
            }

            cts.Dispose();
        }
    }

    /// <summary>
    /// Aplica los diagnósticos de un análisis que la vista ya validó contra el
    /// texto vigente del editor.
    /// </summary>
    public void ApplyAnalysis(DocumentAnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        ApplyDiagnostics(result.Diagnostics);
    }

    /// <summary>
    /// Aplica una acción rápida (code action) sobre el documento usando el
    /// rango y el texto de reemplazo propuestos por el servicio de lenguaje.
    /// </summary>
    public void ApplyQuickFix(QuickFixAction action)
    {
        ArgumentNullException.ThrowIfNull(action);

        // El documento del servicio está normalizado con saltos \n; sus
        // posiciones se usan directamente sobre el texto canónico.
        string text;
        lock (documentGate)
        {
            text = documentText;
        }

        // Calcular el offset absoluto base 0 a partir de línea/columna base 1.
        int startOffset = GetOffsetFromLineColumn(text, action.StartLine, action.StartColumn);
        int endOffset = GetOffsetFromLineColumn(text, action.EndLine, action.EndColumn);

        if (startOffset < 0 || endOffset <= startOffset || endOffset > text.Length)
        {
            SetStatusText("No se pudo aplicar la acción rápida: posición inválida.");
            return;
        }

        string before = text[..startOffset];
        string after = text[endOffset..];
        string newText = before + action.ReplacementText + after;

        // Actualizar el documento en el LSP y marcar cambios no guardados.
        // Una mutación programática invalida cualquier suggestion que siguiera
        // abierta, aunque el editor no dispare SelectionChanged.
        InvalidateCompletions();
        string normalized = DocumentText.Normalize(newText);
        lock (documentGate)
        {
            documentText = normalized;
            documentVersion++;
            LspServer.UpdateDocument(DocumentUri, normalized, documentVersion);
        }

        CurrentSourceText = normalized;
        UpdateCurrentText(normalized);
        SetStatusText($"Acción rápida aplicada: {action.Title}");
        QuickFixActions.Clear();

        // Notificar a la vista con el nuevo texto y la posición del caret
        // (el final del texto reemplazado) para que sincronice el editor.
        int caretOffset = Math.Clamp(
            startOffset + action.ReplacementText.Length,
            0,
            normalized.Length);
        DocumentTextReplaced?.Invoke(normalized, caretOffset);

        // Reprogramar el análisis para actualizar diagnósticos y resaltado.
        AnalysisRequested?.Invoke();
    }

    /// <summary>
    /// Genera la declaración de la rutina referenciada bajo el caret cuando el
    /// servicio de lenguaje confirma que la referencia está sin resolver.
    /// </summary>
    public void GenerateRoutineFromReference()
    {
        if (!HasOpenDocument)
        {
            SetStatusText("Generación de rutinas no disponible: no hay documento activo.");
            return;
        }

        string text;
        int version;
        lock (documentGate)
        {
            text = documentText;
            version = documentVersion;
        }

        var caret = new Position(Math.Max(0, CurrentLine - 1), Math.Max(0, CurrentCol - 1));
        ContextualCommand? command = LspServer
            .GetContextualCommands(DocumentUri, caret)
            .FirstOrDefault(candidate => string.Equals(
                candidate.Name,
                ShellCommands.GenerateRoutineFromReference,
                StringComparison.Ordinal));
        if (command is null)
        {
            SetStatusText("Sitúa el cursor sobre el nombre de una rutina faltante en ipr.flowCall.");
            return;
        }

        if (command.SnapshotVersion != version)
        {
            SetStatusText("El documento cambió desde el análisis; vuelve a ejecutar el comando.");
            return;
        }

        int startOffset = GetOffsetFromLineColumn(
            text,
            command.Edit.Range.Start.Line + 1,
            command.Edit.Range.Start.Character + 1);
        if (startOffset < 0 || startOffset > text.Length)
        {
            SetStatusText("No se pudo generar la rutina: posición de inserción inválida.");
            return;
        }

        string newText = text[..startOffset] + command.Edit.NewText + text[startOffset..];
        InvalidateCompletions();
        string normalized = DocumentText.Normalize(newText);
        lock (documentGate)
        {
            documentText = normalized;
            documentVersion++;
            LspServer.UpdateDocument(DocumentUri, normalized, documentVersion);
        }

        CurrentSourceText = normalized;
        UpdateCurrentText(normalized);
        SetStatusText($"Rutina generada: {command.Title}");
        QuickFixActions.Clear();

        int caretOffset = Math.Clamp(
            startOffset + command.Edit.NewText.Length,
            0,
            normalized.Length);
        DocumentTextReplaced?.Invoke(normalized, caretOffset);
        AnalysisRequested?.Invoke();
    }

    /// <summary>
    /// Solicita suggestions sin ejecutar lexer, parser ni semántica en el hilo
    /// de interfaz.
    /// </summary>
    public async Task RequestLspCompletionsAsync(
        string sourceCode,
        Position requestedCaret,
        bool openPopup = true,
        CancellationToken cancellationToken = default)
    {
        int previousVersion = Volatile.Read(ref documentVersion);
        string normalized = DocumentText.Normalize(sourceCode);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            InvalidateCompletions();
            return;
        }

        UpdateDocument(normalized);
        int currentVersion = Volatile.Read(ref documentVersion);
        int requestVersion = BeginCompletionRequest();

        CompletionList lspCompletions;
        try
        {
            lspCompletions = await Task.Run(
                () => LspServer.GetCompletions(DocumentUri, requestedCaret, cancellationToken),
                cancellationToken).ConfigureAwait(true);

            // La comprobación vive dentro del try: una cancelación posterior al
            // await no debe escapar del método ni llegar al llamante.
            cancellationToken.ThrowIfCancellationRequested();

            if (!CanPublishCompletions(lspCompletions, currentVersion, requestVersion))
            {
                if (currentVersion != previousVersion)
                {
                    AnalysisRequested?.Invoke();
                }

                return;
            }

            PublishCompletions(lspCompletions, currentVersion, requestedCaret, openPopup, normalized);
        }
        catch (OperationCanceledException)
        {
            // Cancelación cooperativa: el usuario siguió escribiendo o movió el
            // caret. Es rutinaria y no se registra como incidencia.
            return;
        }
        catch (Exception ex)
        {
            _incidentRecorder.RecordException(
                ex,
                "EditorViewModel.RequestLspCompletionsAsync",
                DocumentUri);
            return;
        }

        if (Volatile.Read(ref documentVersion) != previousVersion)
        {
            AnalysisRequested?.Invoke();
        }
    }

    /// <summary>
    /// Indica si la sesión de completado sigue perteneciendo al texto y al
    /// caret actuales. La identidad de una sesión se define por contenido y
    /// posición, no por contadores internos que pueden cambiar por análisis,
    /// resaltado o formateo en segundo plano.
    /// </summary>
    public bool IsCompletionCurrent(Position caret) =>
        IsIntelliSenseOpen &&
        string.Equals(completionText, CurrentText, StringComparison.Ordinal) &&
        completionCaret == caret;

    /// <summary>Texto normalizado que abrió la sesión de IntelliSense vigente.</summary>
    public string CompletionPublishedText => completionText;

    /// <summary>Caret publicado por la sesión de IntelliSense vigente.</summary>
    public Position CompletionPublishedCaret => completionCaret;

    /// <summary>Primer error navegable del documento, si lo hay.</summary>
    public DiagnosticItem? FirstErrorDiagnostic =>
        Diagnostics.FirstOrDefault(diagnostic => diagnostic.IsError && diagnostic.CanNavigate);

    /// <summary>Primera advertencia navegable del documento, si la hay.</summary>
    public DiagnosticItem? FirstWarningDiagnostic =>
        Diagnostics.FirstOrDefault(diagnostic => diagnostic.IsWarning && diagnostic.CanNavigate);

    void IRecipient<GoToFirstErrorDiagnosticMessage>.Receive(GoToFirstErrorDiagnosticMessage _)
        => RunOnUiThread(GoToFirstErrorDiagnostic);

    void IRecipient<GoToFirstWarningDiagnosticMessage>.Receive(GoToFirstWarningDiagnosticMessage _)
        => RunOnUiThread(GoToFirstWarningDiagnostic);

    void IRecipient<PaletteOpenedMessage>.Receive(PaletteOpenedMessage _)
        => RunOnUiThread(() =>
        {
            commandPaletteOpen = true;
            InvalidateCompletions();
        });

    void IRecipient<PaletteClosedMessage>.Receive(PaletteClosedMessage _)
        => RunOnUiThread(() => commandPaletteOpen = false);

    void IRecipient<ThemeChangedMessage>.Receive(ThemeChangedMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RunOnUiThread(() => UpdateTheme(message.IsDark));
    }    

    /// <summary>
    /// Actualiza el documento solo si el texto cambió y devuelve la versión
    /// vigente. Evita reanálisis por sincronizaciones redundantes.
    /// </summary>
    private int UpdateDocument(string normalized)
    {
        lock (documentGate)
        {
            if (string.Equals(normalized, documentText, StringComparison.Ordinal))
            {
                return documentVersion;
            }

            documentText = normalized;
            documentVersion++;
            LspServer.UpdateDocument(DocumentUri, normalized, documentVersion);
            return documentVersion;
        }
    }

    /// <summary>
    /// Mantiene el estado «documento vacío» y limpia todo lo que dependa de un
    /// análisis vigente cuando el editor se queda sin contenido.
    /// </summary>
    private void UpdateDocumentEmptyState(string normalizedText)
    {
        bool isEmpty = string.IsNullOrWhiteSpace(normalizedText);
        if (isEmpty == documentIsEmpty)
        {
            return;
        }

        documentIsEmpty = isEmpty;
        if (!isEmpty)
        {
            return;
        }

        CancelPendingAnalysis();
        lspDiagnostics.Clear();
        buildDiagnostics.Clear();
        QuickFixActions.Clear();
        InvalidateCompletions();
        RebuildVisibleDiagnostics();
    }

    /// <summary>Cancela el análisis en curso, si lo hay.</summary>
    private void CancelPendingAnalysis()
    {
        CancellationTokenSource? cts;
        lock (documentGate)
        {
            cts = analysisCts;
            analysisCts = null;
        }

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

    private void ApplyDiagnostics(IReadOnlyList<LspDiagnostic> diagnostics)
    {
        lspDiagnostics.Clear();
        foreach (LspDiagnostic diagnostic in diagnostics)
        {
            lspDiagnostics.Add(CreateLspDiagnostic(diagnostic));
        }

        RebuildVisibleDiagnostics();

        // Calcular acciones rápidas para el primer diagnóstico que las tenga.
        UpdateQuickFixActions();
    }

    /// <summary>
    /// Sustituye los diagnósticos del último build aplicable y reconstruye la
    /// colección visible sin tocar los diagnósticos del LSP.
    /// </summary>
    /// <param name="diagnostics">Diagnósticos del <c>.fproj</c> y del compilador.</param>
    /// <param name="snapshots">Texto compilado por ruta absoluta de origen.</param>
    public void ApplyBuildDiagnostics(
        IReadOnlyList<CoreDiagnostic> diagnostics,
        IReadOnlyDictionary<string, string> snapshots)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(snapshots);

        buildDiagnostics.Clear();
        var lineStarts = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        foreach (CoreDiagnostic diagnostic in diagnostics)
        {
            // En una publicación multi-proyecto el build abarca todas las
            // fuentes, pero el editor solo muestra los diagnósticos del
            // documento activo. Los diagnósticos sin ubicación (proyecto o
            // workspace) se conservan.
            string? diagnosticPath = diagnostic.Location?.FilePath;
            if (!string.IsNullOrWhiteSpace(diagnosticPath)
                && !string.Equals(
                    diagnosticPath,
                    SourceFilePath,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            buildDiagnostics.Add(CreateBuildDiagnostic(diagnostic, snapshots, lineStarts));
        }

        RebuildVisibleDiagnostics();
    }

    /// <summary>Descarta los diagnósticos del build anterior.</summary>
    public void ClearBuildDiagnostics()
    {
        if (buildDiagnostics.Count == 0)
        {
            return;
        }

        buildDiagnostics.Clear();
        RebuildVisibleDiagnostics();
    }

    private DiagnosticItem CreateLspDiagnostic(LspDiagnostic diagnostic)
    {
        Position start = diagnostic.Range.Start;
        Position end = diagnostic.Range.End;
        return new DiagnosticItem
        {
            Code = string.IsNullOrWhiteSpace(diagnostic.Code) ? "LSP" : diagnostic.Code,
            Severity = diagnostic.Severity switch
            {
                DiagnosticSeverity.Error => "Error",
                DiagnosticSeverity.Warning => "Advertencia",
                DiagnosticSeverity.Information => "Información",
                _ => "Sugerencia"
            },
            Message = diagnostic.Message,
            Line = start.Line + 1,
            Column = start.Character + 1,
            EndLine = end.Line + 1,
            EndColumn = end.Character + 1,
            IsError = diagnostic.Severity is DiagnosticSeverity.Error,
            IsWarning = diagnostic.Severity is DiagnosticSeverity.Warning,
            Origin = DiagnosticOrigin.LanguageService,
            SourceFilePath = SourceFilePath,
            HasLocation = true,
            CanNavigate = true
        };
    }

    private DiagnosticItem CreateBuildDiagnostic(
        CoreDiagnostic diagnostic,
        IReadOnlyDictionary<string, string> snapshots,
        Dictionary<string, int[]> lineStarts)
    {
        string? filePath = diagnostic.Location?.FilePath;
        bool hasLocation = diagnostic.Location is not null;
        int line = diagnostic.Location?.Line ?? 0;
        int column = diagnostic.Location?.Column ?? 0;
        int endLine = line;
        int endColumn = hasLocation ? column + 1 : 0;

        if (hasLocation
            && diagnostic.Span is { } span
            && !string.IsNullOrWhiteSpace(filePath)
            && snapshots.TryGetValue(filePath, out string? snapshot))
        {
            int[] starts = GetLineStarts(filePath, snapshot, lineStarts);
            (endLine, endColumn) = GetLineColumn(starts, snapshot.Length, span.End);
            if (endLine == line && endColumn <= column)
            {
                endColumn = column + 1;
            }
        }

        bool isError = diagnostic.Severity is CoreDiagnosticSeverity.Error;
        bool isWarning = diagnostic.Severity is CoreDiagnosticSeverity.Warning;
        bool canNavigate = hasLocation
            && !string.IsNullOrWhiteSpace(filePath)
            && IsActiveDocument(filePath);

        return new DiagnosticItem
        {
            Code = diagnostic.Id,
            Severity = diagnostic.Severity switch
            {
                CoreDiagnosticSeverity.Error => "Error",
                CoreDiagnosticSeverity.Warning => "Advertencia",
                _ => "Información"
            },
            Message = diagnostic.Message,
            Line = line,
            Column = column,
            EndLine = endLine,
            EndColumn = endColumn,
            IsError = isError,
            IsWarning = isWarning,
            Origin = DiagnosticOrigin.Build,
            SourceFilePath = filePath,
            HasLocation = hasLocation,
            CanNavigate = canNavigate
        };
    }

    private bool IsActiveDocument(string filePath)
    {
        if (string.IsNullOrEmpty(SourceFilePath))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(filePath),
                SourceFilePath,
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or NotSupportedException
            or IOException
            or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static int[] GetLineStarts(
        string filePath,
        string text,
        Dictionary<string, int[]> cache)
    {
        if (cache.TryGetValue(filePath, out int[]? cached))
        {
            return cached;
        }

        var starts = new List<int> { 0 };
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                starts.Add(index + 1);
            }
        }

        int[] result = [.. starts];
        cache[filePath] = result;
        return result;
    }

    private static (int Line, int Column) GetLineColumn(int[] lineStarts, int textLength, int offset)
    {
        int clamped = Math.Clamp(offset, 0, textLength);
        int index = Array.BinarySearch(lineStarts, clamped);
        if (index < 0)
        {
            index = ~index - 1;
        }

        if (index < 0)
        {
            index = 0;
        }

        return (index + 1, clamped - lineStarts[index] + 1);
    }

    private void RebuildVisibleDiagnostics()
    {
        Diagnostics.Clear();
        var seen = new Dictionary<string, DiagnosticItem>(StringComparer.Ordinal);

        foreach (DiagnosticItem diagnostic in lspDiagnostics)
        {
            diagnostic.Origin = DiagnosticOrigin.LanguageService;
            if (seen.TryAdd(GetDiagnosticKey(diagnostic), diagnostic))
            {
                Diagnostics.Add(diagnostic);
            }
        }

        foreach (DiagnosticItem diagnostic in buildDiagnostics)
        {
            diagnostic.Origin = DiagnosticOrigin.Build;
            string key = GetDiagnosticKey(diagnostic);
            if (seen.TryAdd(key, diagnostic))
            {
                Diagnostics.Add(diagnostic);
                continue;
            }

            // Si el mismo diagnóstico ya lo reportó el LSP se conserva la
            // entrada del LSP (puede tener quick-fix) y solo se anota que
            // también lo confirmó el build.
            if (seen[key].Origin is DiagnosticOrigin.LanguageService)
            {
                seen[key].Origin = DiagnosticOrigin.Both;
            }
        }

        int errors = Diagnostics.Count(diagnostic => diagnostic.IsError);
        int warnings = Diagnostics.Count(diagnostic => diagnostic.IsWarning);
        DiagnosticErrorCount = errors;
        DiagnosticWarningCount = warnings;
        Messenger.Send(new DiagnosticsSummaryChangedMessage(errors, warnings));
        DiagnosticsChanged?.Invoke();
    }

    private static string GetDiagnosticKey(DiagnosticItem diagnostic) =>
        string.Join(
            '|',
            (diagnostic.SourceFilePath ?? string.Empty).ToUpperInvariant(),
            diagnostic.Code,
            diagnostic.Severity,
            diagnostic.Message,
            diagnostic.Line,
            diagnostic.Column,
            diagnostic.EndLine,
            diagnostic.EndColumn);

    private void UpdateQuickFixActions()
    {
        QuickFixActions.Clear();

        // Las correcciones se calculan en el servicio de lenguaje. La IDE solo
        // adapta sus rangos y textos al modelo que consume el editor.
        IReadOnlyList<LspCodeAction> languageActions = LspServer.GetCodeActions(DocumentUri);
        IReadOnlyList<QuickFixAction> actions = _quickFixService.GetActions(languageActions);
        foreach (QuickFixAction action in actions)
        {
            QuickFixActions.Add(action);
        }
    }

    private int BeginCompletionRequest()
    {
        InvalidateCompletions();
        return Volatile.Read(ref completionRequestVersion);
    }

    private bool CanPublishCompletions(
        CompletionList completions,
        int currentVersion,
        int requestVersion) =>
        requestVersion == Volatile.Read(ref completionRequestVersion) &&
        currentVersion == Volatile.Read(ref documentVersion) &&
        completions.Version is int snapshotVersion &&
        snapshotVersion == currentVersion;

    private void PublishCompletions(
        CompletionList completions,
        int currentVersion,
        Position requestedCaret,
        bool openPopup,
        string publishedText)
    {
        if (commandPaletteOpen)
        {
            // La paleta de comandos y el overlay son superficies excluyentes.
            // Una solicitud que quedó pendiente no puede reabrir IntelliSense
            // detrás de la paleta.
            return;
        }

        Volatile.Write(ref completionVersion, completions.Version ?? currentVersion);
        completionCaret = completions.Caret ?? requestedCaret;
        completionText = DocumentText.Normalize(publishedText);
        UpdateCurrentText(completionText);
        CompletionContext = completions.Context ?? string.Empty;

        var items = new ObservableCollection<CompletionItem>();
        foreach (LspCompletionItem lspItem in completions.Items)
        {
            items.Add(CompletionItem.FromLsp(lspItem, completions.ReplaceRange));
        }

        CompletionItems = items;
        if (CompletionItems.Count > 0)
        {
            SelectCompletion(CompletionItems[0]);
            if (openPopup)
            {
                IsIntelliSenseOpen = true;
            }
        }
        else
        {
            InvalidateCompletions("LSP no devolvió sugerencias para este contexto");
            SetStatusText("IntelliSense: sin sugerencias para el contexto actual.");
        }
    }

    private static int GetOffsetFromLineColumn(string text, int line1Based, int column1Based)
    {
        int line = Math.Clamp(line1Based - 1, 0, int.MaxValue);
        int column = Math.Clamp(column1Based - 1, 0, int.MaxValue);

        int offset = 0;
        int currentLine = 0;

        while (offset < text.Length && currentLine < line)
        {
            if (text[offset] == '\n')
            {
                currentLine++;
            }

            offset++;
        }

        // Avanzar 'column' caracteres dentro de la línea.
        int charsInLine = 0;
        while (offset < text.Length && charsInLine < column && text[offset] != '\n')
        {
            offset++;
            charsInLine++;
        }

        return Math.Clamp(offset, 0, text.Length);
    }

    /// <summary>
    /// Recalcula el estado de cambios sin guardar y lo publica por mensajería.
    /// </summary>
    private void RefreshDirtyState(bool force = false)
    {
        bool dirty = !string.IsNullOrEmpty(SourceFilePath)
            && !string.Equals(CurrentText, savedText, StringComparison.Ordinal);

        if (!force && dirty == IsDirty)
        {
            return;
        }

        IsDirty = dirty;
        Messenger.Send(new DocumentDirtyChangedMessage(dirty));
    }

    /// <summary>Publica un mensaje de estado en la barra de estado.</summary>
    public void SetStatusText(string text)
        => Messenger.Send(new StatusTextChangedMessage(text));

    /// <summary>
    /// Registra una incidencia del componente de editor.
    /// </summary>
    public void RecordException(Exception exception, string source)
        => _incidentRecorder.RecordException(exception, source, DocumentUri);

    /// <summary>
    /// Registra una incidencia informativa del componente de editor.
    /// </summary>
    public void RecordInfo(string code, string message, string source, string? context = null)
        => _incidentRecorder.RecordInfo(code, message, source, context);
}
