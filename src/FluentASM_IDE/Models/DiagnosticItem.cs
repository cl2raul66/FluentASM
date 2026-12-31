using FluentASM_IDE.Helpers;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Models;

/// <summary>
/// Diagnóstico actual del documento, traducido a coordenadas base 1 para
/// mostrarlo al usuario y aplicarlo sobre el editor.
/// </summary>
public sealed class DiagnosticItem
{
    private static readonly SolidColorBrush ErrorBrush = ThemeResources.Brush("SeverityErrorBrush");
    private static readonly SolidColorBrush WarningBrush = ThemeResources.Brush("SeverityWarningBrush");
    private static readonly SolidColorBrush InformationBrush = ThemeResources.Brush("SeverityInfoBrush");

    public required string Code { get; init; }

    public required string Severity { get; init; }

    public required string Message { get; init; }

    /// <summary>Línea base 1.</summary>
    public required int Line { get; init; }

    /// <summary>Columna base 1.</summary>
    public required int Column { get; init; }

    /// <summary>Línea final base 1 (inclusiva para mostrar).</summary>
    public required int EndLine { get; init; }

    /// <summary>Columna final base 1 (exclusiva para mostrar).</summary>
    public required int EndColumn { get; init; }

    public required bool IsError { get; init; }

    public required bool IsWarning { get; init; }

    /// <summary>Origen del diagnóstico (LSP, build o ambos).</summary>
    public DiagnosticOrigin Origin { get; set; } = DiagnosticOrigin.LanguageService;

    /// <summary>Ruta absoluta del archivo al que pertenece el rango, si se conoce.</summary>
    public string? SourceFilePath { get; init; }

    /// <summary>Indica si el diagnóstico tiene una ubicación física utilizable.</summary>
    public bool HasLocation { get; init; } = true;

    /// <summary>Indica si el diagnóstico puede seleccionarse en el documento activo.</summary>
    public bool CanNavigate { get; init; } = true;

    public string Location => !HasLocation
        ? (string.IsNullOrWhiteSpace(SourceFilePath)
            ? "proyecto"
            : Path.GetFileName(SourceFilePath))
        : Line == EndLine
            ? $"{Line}:{Column}"
            : $"{Line}:{Column}-{EndLine}:{EndColumn}";

    public SolidColorBrush SeverityBrush => IsError
        ? ErrorBrush
        : Severity == "Advertencia"
            ? WarningBrush
            : InformationBrush;
}
