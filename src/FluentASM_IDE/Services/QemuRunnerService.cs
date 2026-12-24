using System.ComponentModel;
using System.Diagnostics;
using FluentASM.Core.Execution;
using FluentASM_IDE.Models;

namespace FluentASM_IDE.Services;

/// <summary>
/// Implementación de <see cref="IQemuRunnerService"/> sobre el ejecutable
/// <c>qemu-system-x86_64</c> y una consola de <c>cmd.exe</c> que permanece
/// abierta al terminar el huésped.
/// </summary>
/// <remarks>
/// <para>
/// La búsqueda replica las ubicaciones ya validadas en
/// <c>FluentASM.Sample</c>: <c>PATH</c> y los directorios estándar de QEMU en
/// Windows. La ruta encontrada se usa de forma absoluta para no depender de que
/// la consola herede el mismo <c>PATH</c>.
/// </para>
/// <para>
/// La consola usa <c>cmd.exe /s /k</c> para que la ventana permanezca visible
/// después de que QEMU termine. <c>-serial mon:stdio</c> es una decisión del
/// lanzador interactivo del IDE; el CLI conserva su propio <c>-serial stdio</c>.
/// </para>
/// </remarks>
public sealed class QemuRunnerService : IQemuRunnerService
{
    private const string QemuExecutable = "qemu-system-x86_64.exe";

    private const string QemuArguments =
        QemuRuntime.CpuCommandLine + " -serial mon:stdio -display none -no-reboot";

    /// <inheritdoc />
    public QemuLaunchResult Launch(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);

        string fullImagePath = Path.GetFullPath(imagePath);
        string? qemuPath = FindQemu();
        if (qemuPath is null)
        {
            return QemuLaunchResult.NotFound(fullImagePath);
        }

        string workingDirectory = Path.GetDirectoryName(fullImagePath)
            ?? Environment.CurrentDirectory;

        // Las rutas viajan por variables de entorno para que cmd no tenga que
        // analizar metacaracteres del nombre del proyecto o de la imagen. Los
        // valores se expanden una sola vez dentro de las comillas.
        const string qemuVariable = "%FLUENTASM_QEMU%";
        const string imageVariable = "%FLUENTASM_IMG%";
        string command =
            $"\"{qemuVariable}\" -drive \"format=raw,file={imageVariable},if=ide\" {QemuArguments}";

        var startInfo = new ProcessStartInfo
        {
            FileName = GetCommandProcessor(),
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,

            // /s hace que cmd retire únicamente las comillas exteriores; así la
            // ruta de QEMU y la de la imagen pueden contener espacios. /v:off
            // evita que un '!' en la ruta active la expansión retardada.
            Arguments = $"/s /v:off /k \"{command}\""
        };

        startInfo.Environment["FLUENTASM_QEMU"] = qemuPath;
        startInfo.Environment["FLUENTASM_IMG"] = fullImagePath;

        try
        {
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return QemuLaunchResult.StartFailed(
                    qemuPath,
                    fullImagePath,
                    "cmd.exe no pudo crear la consola de ejecución.");
            }
        }
        catch (Exception exception) when (
            exception is Win32Exception
            or InvalidOperationException
            or IOException
            or UnauthorizedAccessException)
        {
            return QemuLaunchResult.StartFailed(
                qemuPath,
                fullImagePath,
                exception.Message);
        }

        return QemuLaunchResult.Launched(qemuPath, fullImagePath);
    }

    private static string GetCommandProcessor()
    {
        string? comspec = Environment.GetEnvironmentVariable("ComSpec");
        return string.IsNullOrWhiteSpace(comspec) ? "cmd.exe" : comspec;
    }

    private static string? FindQemu()
    {
        foreach (string name in new[] { QemuExecutable, "qemu-system-x86_64" })
        {
            if (FindOnPath(name) is { } onPath)
            {
                return onPath;
            }
        }

        foreach (string candidate in StandardQemuPaths())
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string? FindOnPath(string fileName)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (string entry in path.Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                string candidate = Path.Combine(entry.Trim('"'), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // Entradas del PATH con caracteres inválidos: se ignoran.
            }
        }

        return null;
    }

    private static IEnumerable<string> StandardQemuPaths()
    {
        if (OperatingSystem.IsWindows())
        {
            string[] roots =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            ];

            foreach (string root in roots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                {
                    yield return Path.Combine(root, "qemu", QemuExecutable);
                }
            }

            yield return @"C:\msys64\mingw64\bin\qemu-system-x86_64.exe";
            yield break;
        }

        yield return "/usr/bin/qemu-system-x86_64";
        yield return "/usr/local/bin/qemu-system-x86_64";
        yield return "/opt/homebrew/bin/qemu-system-x86_64";
    }
}
