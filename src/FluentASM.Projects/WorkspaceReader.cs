using FluentASM.Core.Diagnostics;
using FluentASM.Core.Projects;

namespace FluentASM.Projects;

/// <summary>
/// Lee archivos <c>.fworkspace</c> de texto simple que agrupan una aplicación y
/// sus partes (<c>CONTRIBUTING.md</c>, Decisión 0019).
/// </summary>
/// <remarks>
/// <para>
/// El formato es una asignación <c>clave = valor</c> por línea, con comentarios
/// <c>//</c>, líneas en blanco y valores entre comillas dobles cuando contienen
/// espacios. Solo se admiten <c>name</c> y <c>project</c>.
/// </para>
/// <para>
/// Los proyectos se cargan con <see cref="FprojReader"/> en el orden de
/// declaración, y cada <c>.fproj</c> conserva sus propios diagnósticos
/// <c>FASM2001</c>–<c>FASM2020</c>.
/// </para>
/// </remarks>
public static class WorkspaceReader
{
    /// <summary>Extensión de los archivos de workspace.</summary>
    public const string Extension = ".fworkspace";

    /// <summary>Clave del nombre del workspace (obligatoria).</summary>
    public const string NameKey = "name";

    /// <summary>Clave de un proyecto declarado (obligatoria, repetible).</summary>
    public const string ProjectKey = "project";

    private const string ValidKeys = "name, project";
    private const string CommentToken = "//";
    private const string ProjectExtension = ".fproj";
    private const string SourcesFolderName = "src";

    /// <summary>
    /// Lee y valida un <c>.fworkspace</c> desde disco, incluidos todos los
    /// <c>.fproj</c> que declara.
    /// </summary>
    /// <param name="workspaceFilePath">Ruta del archivo <c>.fworkspace</c>.</param>
    public static WorkspaceReadResult Read(string workspaceFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceFilePath);

        var bag = new DiagnosticBag();
        var fullPath = Path.GetFullPath(workspaceFilePath);

        if (!File.Exists(fullPath))
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceFileNotFound,
                $"No se encontró el archivo de workspace '{workspaceFilePath}'.");
            return WorkspaceReadResult.Failed(bag);
        }

        string text;
        try
        {
            text = File.ReadAllText(fullPath);
        }
        catch (IOException exception)
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceFileNotFound,
                $"No se pudo leer el archivo de workspace '{workspaceFilePath}': {exception.Message}");
            return WorkspaceReadResult.Failed(bag);
        }
        catch (UnauthorizedAccessException exception)
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceFileNotFound,
                $"No se pudo leer el archivo de workspace '{workspaceFilePath}': {exception.Message}");
            return WorkspaceReadResult.Failed(bag);
        }

        return Parse(text, fullPath, bag);
    }

    /// <summary>
    /// Interpreta el contenido de un <c>.fworkspace</c> sin leer el archivo de
    /// workspace, cargando los <c>.fproj</c> declarados desde disco.
    /// </summary>
    /// <param name="text">Contenido completo del archivo.</param>
    /// <param name="workspaceFilePath">Ruta del workspace, usada para resolver proyectos y validar el nombre.</param>
    /// <param name="diagnostics">Bolsa compartida opcional; si se omite se crea una nueva.</param>
    public static WorkspaceReadResult Parse(
        string text,
        string workspaceFilePath,
        DiagnosticBag? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceFilePath);

        var bag = diagnostics ?? new DiagnosticBag();
        var fullPath = Path.GetFullPath(workspaceFilePath);
        var workspaceDirectory = Path.GetDirectoryName(fullPath)
            ?? Directory.GetCurrentDirectory();

        FieldValue? name = null;
        var projectEntries = new List<FieldValue>();

        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var lineNumber = index + 1;
            var line = StripComment(lines[index]).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var separator = line.IndexOf('=', StringComparison.Ordinal);
            var lineLocation = new SourceLocation(fullPath, lineNumber, 1);
            if (separator <= 0 || separator == line.Length - 1)
            {
                bag.Error(
                    WorkspaceDiagnosticIds.WorkspaceSyntaxError,
                    "Se esperaba una asignación con la forma 'clave = valor'.",
                    lineLocation);
                continue;
            }

            var key = line[..separator].Trim();
            var value = Unquote(line[(separator + 1)..].Trim());
            var valueLocation = new SourceLocation(fullPath, lineNumber, separator + 2);

            if (key.Length == 0)
            {
                bag.Error(
                    WorkspaceDiagnosticIds.WorkspaceSyntaxError,
                    "La clave de la asignación está vacía.",
                    valueLocation);
                continue;
            }

            if (value.Length == 0)
            {
                bag.Error(
                    WorkspaceDiagnosticIds.WorkspaceSyntaxError,
                    $"La clave '{key}' no tiene valor.",
                    valueLocation);
                continue;
            }

            switch (key)
            {
                case NameKey when name is null:
                    name = new FieldValue(value, valueLocation);
                    break;

                case NameKey:
                    bag.Error(
                        WorkspaceDiagnosticIds.WorkspaceSyntaxError,
                        "La clave 'name' está declarada más de una vez.",
                        valueLocation);
                    break;

                case ProjectKey:
                    projectEntries.Add(new FieldValue(value, valueLocation));
                    break;

                default:
                    bag.Error(
                        WorkspaceDiagnosticIds.WorkspaceSyntaxError,
                        $"Clave desconocida '{key}'. Claves válidas: {ValidKeys}.",
                        valueLocation);
                    break;
            }
        }

        if (name is { } workspaceName)
        {
            if (!FprojSyntax.IsValidIdentifier(workspaceName.Value))
            {
                bag.Error(
                    WorkspaceDiagnosticIds.WorkspaceSyntaxError,
                    $"El nombre '{workspaceName.Value}' no es válido: debe empezar con "
                    + "minúscula y usar camelCase (letras, dígitos y guion bajo).",
                    workspaceName.Location);
            }

            var expectedFileName = workspaceName.Value + Extension;
            var actualFileName = Path.GetFileName(fullPath);
            if (!string.Equals(actualFileName, expectedFileName, StringComparison.Ordinal))
            {
                bag.Error(
                    WorkspaceDiagnosticIds.WorkspaceNameMismatch,
                    $"El archivo de workspace debe llamarse '{expectedFileName}' para coincidir "
                    + $"con el nombre '{workspaceName.Value}' (nombre actual: '{actualFileName}').",
                    workspaceName.Location);
            }
        }
        else
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceFieldMissing,
                "Falta el campo 'name' con el nombre del workspace.");
        }

        if (projectEntries.Count == 0)
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceFieldMissing,
                "Falta al menos un campo 'project' con un archivo .fproj del workspace.");
        }

        if (bag.HasErrors)
        {
            return WorkspaceReadResult.Failed(bag);
        }

        var declaredProjects = new List<(FieldValue Entry, string FullPath)>(projectEntries.Count);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in projectEntries)
        {
            var projectFullPath = ResolveProjectPath(
                entry,
                workspaceDirectory,
                bag);
            if (projectFullPath is null)
            {
                continue;
            }

            if (!seenPaths.Add(projectFullPath))
            {
                bag.Error(
                    WorkspaceDiagnosticIds.WorkspaceProjectDuplicated,
                    $"El proyecto '{entry.Value}' está declarado más de una vez.",
                    entry.Location);
                continue;
            }

            declaredProjects.Add((entry, projectFullPath));
        }

        var projects = new List<FluentProject>(declaredProjects.Count);
        var locations = new Dictionary<string, SourceLocation>(StringComparer.OrdinalIgnoreCase);
        foreach (var (entry, projectFullPath) in declaredProjects)
        {
            locations[projectFullPath] = entry.Location;
            var readResult = FprojReader.Read(projectFullPath, bag);
            if (readResult.Project is { } project)
            {
                projects.Add(project);
            }
        }

        if (bag.HasErrors)
        {
            return WorkspaceReadResult.Failed(bag);
        }

        ValidateRoles(projects, locations, bag);
        if (bag.HasErrors)
        {
            return WorkspaceReadResult.Failed(bag);
        }

        var resolvedName = name!.Value;
        return WorkspaceReadResult.Succeeded(
            new FluentWorkspace(resolvedName.Value, fullPath, projects),
            bag);
    }

    private static string? ResolveProjectPath(
        FieldValue entry,
        string workspaceDirectory,
        DiagnosticBag bag)
    {
        var value = entry.Value;
        if (Path.IsPathRooted(value))
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceProjectPathInvalid,
                $"La ruta de proyecto '{value}' debe ser relativa al workspace.",
                entry.Location);
            return null;
        }

        if (!string.Equals(
                Path.GetExtension(value),
                ProjectExtension,
                StringComparison.OrdinalIgnoreCase))
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceProjectPathInvalid,
                $"La ruta de proyecto '{value}' debe terminar en '{ProjectExtension}'.",
                entry.Location);
            return null;
        }

        var fullPath = Path.GetFullPath(Path.Combine(workspaceDirectory, value));
        var relativePath = Path.GetRelativePath(workspaceDirectory, fullPath);
        if (Path.IsPathRooted(relativePath)
            || string.Equals(relativePath, "..", StringComparison.Ordinal)
            || relativePath.StartsWith(
                ".." + Path.DirectorySeparatorChar,
                StringComparison.Ordinal))
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceProjectPathInvalid,
                $"La ruta de proyecto '{value}' sale del directorio del workspace.",
                entry.Location);
            return null;
        }

        var segments = relativePath.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2
            || !string.Equals(segments[0], SourcesFolderName, StringComparison.OrdinalIgnoreCase))
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceProjectPathInvalid,
                $"La ruta de proyecto '{value}' debe estar bajo '{SourcesFolderName}/'.",
                entry.Location);
            return null;
        }

        return fullPath;
    }

    private static void ValidateRoles(
        List<FluentProject> projects,
        Dictionary<string, SourceLocation> locations,
        DiagnosticBag bag)
    {
        var applications = projects.Where(project => project.IsApplication).ToList();
        if (applications.Count != 1)
        {
            var location = applications.Count > 1
                ? locations[applications[1].ProjectFilePath]
                : locations[projects[0].ProjectFilePath];
            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceApplicationCountInvalid,
                $"El workspace debe declarar exactamente una aplicación con 'kind = "
                + $"{FprojSyntax.KindApplication}'; se encontraron {applications.Count}.",
                location);
            return;
        }

        var parts = projects.Where(project => project.IsPart).ToList();
        if (parts.Count == 0)
        {
            bag.Error(
                WorkspaceDiagnosticIds.WorkspacePartMissing,
                "Un workspace multi-proyecto debe declarar al menos una parte con 'kind = "
                + $"{FprojSyntax.KindPart}'.",
                locations[applications[0].ProjectFilePath]);
            return;
        }

        var architecture = applications[0].Architecture;
        foreach (var part in parts)
        {
            if (part.Architecture == architecture)
            {
                continue;
            }

            bag.Error(
                WorkspaceDiagnosticIds.WorkspaceArchitectureMismatch,
                $"La parte '{part.Name}' usa arquitectura {part.Architecture} y la aplicación "
                + $"'{applications[0].Name}' usa {architecture}; toda la publicación debe compartirla.",
                locations[part.ProjectFilePath]);
        }
    }

    private static string StripComment(string line)
    {
        var commentIndex = line.IndexOf(CommentToken, StringComparison.Ordinal);
        return commentIndex < 0 ? line : line[..commentIndex];
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && value[0] == '"' && value[^1] == '"'
            ? value[1..^1]
            : value;

    private readonly record struct FieldValue(string Value, SourceLocation Location);
}
