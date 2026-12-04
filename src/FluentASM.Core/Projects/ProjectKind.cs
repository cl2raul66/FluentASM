namespace FluentASM.Core.Projects;

/// <summary>
/// Papel de un proyecto dentro de una publicación multi-proyecto
/// (<c>CONTRIBUTING.md</c>, Decisión 0019).
/// </summary>
public enum ProjectKind
{
    /// <summary>
    /// Proyecto que declara la entrada del programa y genera el artefacto
    /// público de la publicación.
    /// </summary>
    Application,

    /// <summary>
    /// Proyecto de código fuente que se integra en una aplicación y no genera
    /// un artefacto autónomo.
    /// </summary>
    Part,
}
