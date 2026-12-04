using FluentASM.Core.Projects;
using FluentASM_IDE.Services;
using CoreDiagnostic = FluentASM.Core.Diagnostics.Diagnostic;

namespace FluentASM_IDE.Models;

/// <summary>
/// Estado de vista de un documento que debe sobrevivir al cambio de proyecto o
/// de fuente: texto, selección, desplazamiento e historial de deshacer.
/// </summary>
public sealed class EditorDocumentState
{
    internal EditorDocumentState(
        string text,
        int selectionStart,
        int selectionEnd,
        double scrollOffset,
        EditorUndoHistory undoHistory,
        string lastNormalizedText)
    {
        Text = text;
        SelectionStart = selectionStart;
        SelectionEnd = selectionEnd;
        ScrollOffset = scrollOffset;
        UndoHistory = undoHistory;
        LastNormalizedText = lastNormalizedText;
    }

    /// <summary>Texto normalizado con saltos <c>\n</c>.</summary>
    public string Text { get; }

    /// <summary>Inicio de la selección en offsets normalizados.</summary>
    public int SelectionStart { get; }

    /// <summary>Fin de la selección en offsets normalizados.</summary>
    public int SelectionEnd { get; }

    /// <summary>Desplazamiento vertical del editor en DIP.</summary>
    public double ScrollOffset { get; }

    /// <summary>Historial de deshacer propio del documento.</summary>
    internal EditorUndoHistory UndoHistory { get; }

    /// <summary>Último texto registrado por el historial de deshacer.</summary>
    internal string LastNormalizedText { get; }

    /// <summary>Crea el estado inicial de un documento recién leído de disco.</summary>
    public static EditorDocumentState Empty(string text) =>
        new(text, 0, 0, 0, new EditorUndoHistory(), text);
}

/// <summary>
/// Sesión de una fuente concreta dentro de un proyecto o workspace. Conserva el
/// texto actual, la línea base guardada y el estado de vista del editor.
/// </summary>
public sealed class WorkspaceDocumentSession
{
    internal WorkspaceDocumentSession(FluentProject project, SourceFile source, string text)
    {
        Project = project;
        Source = source;
        Text = text;
        SavedText = text;
        EditorState = EditorDocumentState.Empty(text);
    }

    /// <summary>Proyecto al que pertenece la fuente.</summary>
    public FluentProject Project { get; }

    /// <summary>Declaración de la fuente dentro del <c>.fproj</c>.</summary>
    public SourceFile Source { get; }

    /// <summary>Ruta absoluta de la fuente.</summary>
    public string FullPath => Source.FullPath;

    /// <summary>Nombre visible del archivo fuente.</summary>
    public string FileName => Path.GetFileName(FullPath);

    /// <summary>URI LSP del documento.</summary>
    public string DocumentUri => new Uri(FullPath).AbsoluteUri;

    /// <summary>Texto vigente normalizado con saltos <c>\n</c>.</summary>
    public string Text { get; set; }

    /// <summary>Último texto guardado en disco.</summary>
    public string SavedText { get; set; }

    /// <summary>Indica si el documento tiene cambios sin guardar.</summary>
    public bool IsDirty => !string.Equals(Text, SavedText, StringComparison.Ordinal);

    /// <summary>Selección, desplazamiento e historial de deshacer del documento.</summary>
    public EditorDocumentState EditorState { get; set; }
}

/// <summary>
/// Estado de un proyecto dentro del workspace: sus documentos y el documento
/// activo recordado.
/// </summary>
public sealed class WorkspaceProjectState
{
    internal WorkspaceProjectState(
        FluentProject project,
        IReadOnlyList<WorkspaceDocumentSession> documents)
    {
        Project = project;
        Documents = documents;
        ActiveDocument = documents.Count > 0 ? documents[0] : null;
    }

    /// <summary>Proyecto resuelto desde su <c>.fproj</c>.</summary>
    public FluentProject Project { get; }

    /// <summary>Fuentes del proyecto, en orden de declaración.</summary>
    public IReadOnlyList<WorkspaceDocumentSession> Documents { get; }

    /// <summary>Documento activo recordado, o el primero si aún no hay ninguno.</summary>
    public WorkspaceDocumentSession? ActiveDocument { get; set; }

    /// <summary>Nombre del proyecto.</summary>
    public string Name => Project.Name;

    /// <summary>Indica si algún documento del proyecto tiene cambios sin guardar.</summary>
    public bool IsDirty => Documents.Any(document => document.IsDirty);
}

/// <summary>
/// Estado compartido por la publicación multi-proyecto: compilación, ejecución
/// y diagnósticos del último build.
/// </summary>
public sealed class WorkspacePublicationState
{
    /// <summary>Estado de la última compilación de la publicación.</summary>
    public BuildState Compilation { get; set; } = BuildState.NotCompiled;

    /// <summary>Estado del último intento de ejecución de la publicación.</summary>
    public ExecutionState Execution { get; set; } = ExecutionState.NotRun;

    /// <summary>Diagnósticos del último build indexados por ruta de origen.</summary>
    public IReadOnlyList<CoreDiagnostic> Diagnostics { get; set; } = [];

    /// <summary>Texto compilado por ruta absoluta de origen.</summary>
    public IReadOnlyDictionary<string, string> SourceSnapshots { get; set; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Descarta el estado de la publicación anterior.</summary>
    public void Reset()
    {
        Compilation = BuildState.NotCompiled;
        Execution = ExecutionState.NotRun;
        Diagnostics = [];
        SourceSnapshots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>Entrada de proyecto del selector del dock de estado.</summary>
/// <param name="Name">Nombre del proyecto.</param>
/// <param name="Role">Rol visible: <c>application</c> o <c>part</c>.</param>
/// <param name="IsActive">Indica si es el proyecto activo.</param>
/// <param name="IsDirty">Indica si tiene documentos con cambios pendientes.</param>
public sealed record WorkspaceProjectItem(
    string Name,
    string Role,
    bool IsActive,
    bool IsDirty);

/// <summary>Entrada de fuente del proyecto activo en el selector del dock.</summary>
/// <param name="Name">Nombre visible del archivo.</param>
/// <param name="FullPath">Ruta absoluta de la fuente.</param>
/// <param name="IsActive">Indica si es el documento activo.</param>
/// <param name="IsDirty">Indica si tiene cambios pendientes.</param>
public sealed record WorkspaceSourceItem(
    string Name,
    string FullPath,
    bool IsActive,
    bool IsDirty);
