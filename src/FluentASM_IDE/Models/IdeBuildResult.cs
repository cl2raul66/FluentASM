using FluentASM.Core.Diagnostics;

namespace FluentASM_IDE.Models;

/// <summary>
/// Resultado de compilar un proyecto desde el IDE, con los datos que necesitan
/// el <em>shell</em> y el editor para actualizar el estado y los diagnósticos.
/// </summary>
/// <param name="Outcome">Resultado final de la compilación.</param>
/// <param name="ProjectName">Nombre resuelto del proyecto.</param>
/// <param name="OutputPath">Ruta absoluta del <c>.x64</c> cuando se intentó escribir.</param>
/// <param name="Diagnostics">Diagnósticos del <c>.fproj</c> y del compilador.</param>
/// <param name="SourceSnapshots">Texto compilado por ruta absoluta de origen.</param>
/// <param name="ErrorMessage">Fallo de E/S o de escritura, sin código <c>FASM</c> inventado.</param>
/// <param name="ImageBytes">
/// Bytes exactos de la imagen plana cuando la compilación fue correcta; se
/// conservan para empaquetar la <c>.img</c> sin releer una <c>.x64</c> que pudo
/// cambiar en disco.
/// </param>
public sealed record IdeBuildResult(
    BuildOutcome Outcome,
    string ProjectName,
    string? OutputPath,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyDictionary<string, string> SourceSnapshots,
    string? ErrorMessage,
    byte[]? ImageBytes = null);
