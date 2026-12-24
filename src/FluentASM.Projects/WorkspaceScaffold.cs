using FluentASM.Core.Diagnostics;
using FluentASM.Core.Projects;

namespace FluentASM.Projects;

/// <summary>
/// Crea en disco un workspace multi-proyecto en texto simple: su
/// <c>.fworkspace</c>, una aplicación y al menos una parte, con la estructura
/// <c>src/&lt;proyecto&gt;/&lt;proyecto&gt;.fproj</c>
/// (<c>CONTRIBUTING.md</c>, Decisión 0035).
/// </summary>
/// <remarks>
/// Valida todos los nombres y la lista de partes antes de escribir, de modo que
/// una orden inválida no deja un árbol a medias. Nunca sobrescribe un destino
/// existente.
/// </remarks>
public static class WorkspaceScaffold
{
    /// <summary>Carpeta que agrupa los proyectos del workspace.</summary>
    public const string SourcesFolderName = "src";

    /// <summary>
    /// Crea <c>&lt;parentDirectory&gt;/&lt;nombre&gt;/</c> con el workspace, la
    /// aplicación y las partes indicadas.
    /// </summary>
    /// <param name="parentDirectory">Directorio donde se crea la carpeta del workspace.</param>
    /// <param name="name">Nombre del workspace; coincide con el archivo.</param>
    /// <param name="applicationName">Proyecto que declara la entrada y la salida.</param>
    /// <param name="partNames">Partes internas, en orden de declaración.</param>
    /// <param name="architecture">Arquitectura compartida por toda la publicación.</param>
    public static ScaffoldResult Create(
        string parentDirectory,
        string name,
        string applicationName,
        IReadOnlyList<string> partNames,
        Architecture architecture = Architecture.X64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parentDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        ArgumentNullException.ThrowIfNull(partNames);

        var bag = new DiagnosticBag();
        ValidateName(name, "workspace", bag);
        ValidateName(applicationName, "aplicación", bag);

        if (partNames.Count == 0)
        {
            bag.Error(
                ScaffoldDiagnosticIds.PartMissing,
                "Un workspace multi-proyecto debe declarar al menos una parte.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal) { applicationName };
        foreach (var partName in partNames)
        {
            ValidateName(partName, "parte", bag);
            if (!names.Add(partName))
            {
                bag.Error(
                    ScaffoldDiagnosticIds.DuplicateName,
                    $"El nombre '{partName}' está repetido entre la aplicación y las partes "
                    + "del workspace.");
            }
        }

        if (architecture != Architecture.X64)
        {
            bag.Error(
                ScaffoldDiagnosticIds.ArchitectureUnsupported,
                $"Arquitectura '{architecture}' no soportada; solo se admite "
                + $"'{ArchitectureNames.SupportedList}'.");
        }

        if (bag.HasErrors)
        {
            return ScaffoldResult.Failed(bag);
        }

        var workspaceDirectory = Path.GetFullPath(Path.Combine(parentDirectory, name));
        if (Directory.Exists(workspaceDirectory) || File.Exists(workspaceDirectory))
        {
            bag.Error(
                ScaffoldDiagnosticIds.TargetExists,
                $"El destino '{workspaceDirectory}' ya existe; no se sobrescribe.");
            return ScaffoldResult.Failed(bag);
        }

        var created = new List<string>(1 + (partNames.Count + 1) * 2);
        try
        {
            Directory.CreateDirectory(workspaceDirectory);

            var workspacePath = Path.Combine(workspaceDirectory, name + WorkspaceReader.Extension);
            ProjectScaffold.WriteFile(
                workspacePath,
                BuildWorkspaceFile(name, applicationName, partNames));
            created.Add(Path.GetFileName(workspacePath));

            WriteProject(workspaceDirectory, applicationName, isPart: false, architecture, created);
            foreach (var partName in partNames)
            {
                WriteProject(workspaceDirectory, partName, isPart: true, architecture, created);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            bag.Error(
                ScaffoldDiagnosticIds.WriteFailed,
                $"No se pudo crear el workspace en '{workspaceDirectory}': {exception.Message}");
            return ScaffoldResult.Failed(bag, created);
        }

        return ScaffoldResult.Succeeded(created, bag);
    }

    private static void WriteProject(
        string workspaceDirectory,
        string projectName,
        bool isPart,
        Architecture architecture,
        List<string> created)
    {
        var projectDirectory = Path.Combine(
            workspaceDirectory,
            SourcesFolderName,
            projectName);
        Directory.CreateDirectory(projectDirectory);

        var options = new ScaffoldOptions
        {
            Name = projectName,
            Architecture = architecture,
            IsPart = isPart,
        };

        var projectPath = Path.Combine(projectDirectory, projectName + ".fproj");
        ProjectScaffold.WriteFile(projectPath, ProjectScaffold.BuildProjectFile(options));
        created.Add(Path.GetRelativePath(workspaceDirectory, projectPath));

        var sourcePath = Path.Combine(projectDirectory, ProjectScaffold.SourceFileName);
        ProjectScaffold.WriteFile(sourcePath, ProjectScaffold.BuildSourceFile(options));
        created.Add(Path.GetRelativePath(workspaceDirectory, sourcePath));
    }

    private static void ValidateName(string name, string role, DiagnosticBag bag)
    {
        if (!FprojSyntax.IsValidIdentifier(name))
        {
            bag.Error(
                ScaffoldDiagnosticIds.InvalidName,
                $"El nombre de {role} '{name}' no es válido: debe empezar con minúscula "
                + "y usar camelCase (letras, dígitos y guion bajo).");
        }
    }

    private static string BuildWorkspaceFile(
        string name,
        string applicationName,
        IReadOnlyList<string> partNames)
    {
        var lines = new List<string>
        {
            $"// Unidad de publicación {name}, creada por 'fluentasm new workspace'.",
            $"// La aplicación {applicationName} compone sus fuentes con las partes del workspace.",
            $"// Solo {applicationName} declara entryPoint y output.",
            string.Empty,
            $"name = {name}",
            string.Empty,
            $"project = {SourcesFolderName}/{applicationName}/{applicationName}.fproj",
        };

        foreach (var partName in partNames)
        {
            lines.Add($"project = {SourcesFolderName}/{partName}/{partName}.fproj");
        }

        return string.Join("\n", lines) + "\n";
    }
}
