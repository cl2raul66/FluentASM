using FluentASM_IDE.Models;

namespace FluentASM_IDE.Messages;

/// <summary>
/// Cambio de coordenadas del cursor en el documento activo.
/// </summary>
public sealed record CursorPositionChangedMessage(int Line, int Column);

/// <summary>
/// Resumen de diagnósticos vigente del documento activo.
/// </summary>
public sealed record DiagnosticsSummaryChangedMessage(int ErrorCount, int WarningCount);

/// <summary>
/// Presentación del proyecto o workspace activo para el dock de estado. El
/// título visible es el nombre del proyecto o «workspace › proyecto», nunca un
/// nombre de archivo <c>.fasm</c> ficticio.
/// </summary>
/// <param name="HasProject">Indica si hay un proyecto o workspace abierto.</param>
/// <param name="IsWorkspace">Indica si el proyecto pertenece a un workspace.</param>
/// <param name="DisplayTitle">Título visible sin extensión ni indicador de cambios.</param>
/// <param name="ToolTip">ToolTip completo con rutas, rol y documentos sucios.</param>
/// <param name="HasPendingChanges">Indica si algún documento tiene cambios pendientes.</param>
/// <param name="DirtyDocumentCount">Número real de documentos con cambios pendientes.</param>
public sealed record ProjectPresentationChangedMessage(
    bool HasProject,
    bool IsWorkspace,
    string DisplayTitle,
    string ToolTip,
    bool HasPendingChanges,
    int DirtyDocumentCount);

/// <summary>
/// Vista del dock de estado vigente después de alternarla. La paleta de
/// comandos actualiza la descripción de <c>/statusdock-view</c> con ella.
/// </summary>
public sealed record StatusDockViewModeChangedMessage(StatusDockViewMode ViewMode);

/// <summary>
/// Rutas y tamaños reales de los últimos artefactos producidos por la
/// publicación. El dock los usa en sus ToolTips sin construir nombres de salida
/// a partir del proyecto activo.
/// </summary>
/// <param name="OutputPath">Ruta absoluta del <c>.x64</c>, si existe.</param>
/// <param name="OutputSize">Tamaño real del <c>.x64</c>, si se pudo leer.</param>
/// <param name="ImagePath">Ruta absoluta de la <c>.img</c>, si se generó.</param>
public sealed record PublicationArtifactsChangedMessage(
    string? OutputPath,
    long? OutputSize,
    string? ImagePath);

/// <summary>
/// URI del documento vigente en el servicio de lenguaje.
/// </summary>
public sealed record DocumentUriChangedMessage(string DocumentUri);

/// <summary>
/// Indica si el editor tiene un documento activo. La paleta de comandos lo usa
/// para no ofrecer comandos de edición sin documento.
/// </summary>
public sealed record DocumentStateChangedMessage(bool HasDocument);

/// <summary>
/// Estado persistente de la compilación para el dock de estado.
/// </summary>
public sealed record BuildStateChangedMessage(BuildState State);

/// <summary>
/// Estado del intento de ejecución para el dock de estado.
/// </summary>
public sealed record ExecutionStateChangedMessage(ExecutionState State);

/// <summary>
/// Tema efectivo de la aplicación, para que los componentes independientes
/// refresquen sus pinceles y recursos derivados.
/// </summary>
public sealed record ThemeChangedMessage(bool IsDark);

/// <summary>
/// El dock de estado solicita navegar al primer error del documento.
/// <para>
/// Se conserva por compatibilidad con otros emisores; la acción principal de
/// los contadores es abrir el buscador de incidencias filtrado.
/// </para>
/// </summary>
public sealed record GoToFirstErrorDiagnosticMessage;

/// <summary>
/// El dock de estado solicita navegar a la primera advertencia del documento.
/// <para>
/// Se conserva por compatibilidad con otros emisores; la acción principal de
/// los contadores es abrir el buscador de incidencias filtrado.
/// </para>
/// </summary>
public sealed record GoToFirstWarningDiagnosticMessage;

/// <summary>
/// El dock de estado solicita abrir el buscador de incidencias filtrado por
/// una de sus dos listas.
/// </summary>
public sealed record OpenIncidentsPaletteMessage(IncidentSection Section);

/// <summary>
/// La paleta de comandos confirma la ejecución de un elemento. El shell es
/// quien decide qué acción concreta corresponde al comando.
/// </summary>
public sealed record PaletteCommandExecutedMessage(CommandPaletteItem Item);

/// <summary>
/// Una paleta (comandos o incidencias) se ha abierto y el editor debe invalidar
/// la sesión de autocompletado vigente.
/// </summary>
public sealed record PaletteOpenedMessage;

/// <summary>
/// Una paleta (comandos o incidencias) se ha cerrado: el editor puede volver a
/// publicar sugerencias.
/// </summary>
public sealed record PaletteClosedMessage;

/// <summary>
/// Mensaje de estado dirigido a la barra de estado inferior.
/// </summary>
public sealed record StatusTextChangedMessage(string Text);

/// <summary>
/// El documento editado ha pasado a estar sucio (o limpio) respecto al último
/// guardado.
/// </summary>
public sealed record DocumentDirtyChangedMessage(bool IsDirty);

/// <summary>
/// El dock de estado solicita activar un proyecto del workspace abierto.
/// </summary>
public sealed record ActivateWorkspaceProjectMessage(string ProjectName);

/// <summary>
/// El dock de estado solicita activar una fuente concreta del workspace.
/// </summary>
public sealed record ActivateWorkspaceDocumentMessage(string FullPath);

/// <summary>
/// Proyectos y fuentes del workspace vigente para el selector del dock.
/// </summary>
/// <param name="IsWorkspace">Indica si hay un workspace multi-proyecto abierto.</param>
/// <param name="ActiveProjectName">Nombre del proyecto activo.</param>
/// <param name="Projects">Proyectos en orden de publicación.</param>
/// <param name="Sources">Fuentes del proyecto activo.</param>
public sealed record WorkspaceProjectsChangedMessage(
    bool IsWorkspace,
    string ActiveProjectName,
    IReadOnlyList<WorkspaceProjectItem> Projects,
    IReadOnlyList<WorkspaceSourceItem> Sources);
