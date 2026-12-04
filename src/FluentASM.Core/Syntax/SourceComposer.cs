using FluentASM.Core.Diagnostics;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Syntax;

/// <summary>
/// Compone varias raíces de <c>sourcesCode.fasm</c> en una única unidad de
/// programa compartida por el compilador y el servicio de lenguaje.
/// </summary>
/// <remarks>
/// La composición no modifica los tokens ni los rangos de cada fuente: las
/// definiciones y rutinas conservan su <see cref="TextSpan"/> original y sus
/// ubicaciones físicas. El resultado es la misma unidad semántica que ya usaba
/// un proyecto con varias entradas <c>source</c>, extendida a varios proyectos.
/// </remarks>
public static class SourceComposer
{
    /// <summary>
    /// Combina las raíces indicadas en orden. Con una sola raíz devuelve la
    /// misma instancia; con varias, reúne datos y rutinas en una unidad nueva.
    /// </summary>
    public static CompilationUnitSyntax Combine(IReadOnlyList<CompilationUnitSyntax> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);

        if (roots.Count == 0)
        {
            throw new ArgumentException("Se necesita al menos una raíz para componer.", nameof(roots));
        }

        if (roots.Count == 1)
        {
            return roots[0];
        }

        var definitions = roots
            .Where(root => root.Data is not null)
            .SelectMany(root => root.Data!.Definitions)
            .ToList();
        var routines = roots
            .Where(root => root.Execute is not null)
            .SelectMany(root => root.Execute!.Routines)
            .ToList();
        var initialize = roots
            .Select(root => root.Initialize)
            .FirstOrDefault(token => token is not null);
        var span = new TextSpan(0, roots.Max(root => root.Span.End));

        return new CompilationUnitSyntax(
            roots[0].ProjectName,
            definitions.Count == 0 ? null : new DataSectionSyntax(null, definitions, span),
            new ExecuteSectionSyntax(null, routines, span),
            initialize,
            span);
    }
}
