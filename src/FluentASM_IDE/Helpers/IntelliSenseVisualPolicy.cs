using System;
using System.Collections.Generic;
using FluentASM.Lsp.Protocol;
using FluentASM_IDE.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Helpers;

/// <summary>Superficie del IDE donde se dibuja un icono de IntelliSense.</summary>
public enum VisualSlot
{
    ListItem,
    CategoryChip,
    QuickInfoHeader,
    HoverHeader,
}

/// <summary>Resultado resuelto de ícono, color y tamaño para un slot.</summary>
public sealed record ResolvedVisual(FluentIconKind Icon, string ColorKey, double SizeDip);

/// <summary>
/// Única autoridad de resolución visual de IntelliSense (Decisión 0049).
/// <para>
/// Precedencia: (1) sobrescritura <b>explícita</b> del IDE declarada aquí o en
/// <c>App.xaml</c>, (2) valor de <c>fdoc.json</c> propagado por el LSP,
/// (3) fallback técnico del IDE. Por defecto <b>no hay ninguna asignación
/// pre-escrita</b>: el IDE recibe todo lo que envía el LSP y solo lo cambia
/// cuando se declara un override explícito.
/// </para>
/// </summary>
public sealed class IntelliSenseVisualPolicy
{
    public static IntelliSenseVisualPolicy Instance { get; } = new();

    private const FluentIconKind FallbackIcon = FluentIconKind.Code;
    private const string FallbackColorKey = "CategoryVerbBrush";

    private readonly Dictionary<string, string> explicitColors = new(StringComparer.Ordinal);
    private readonly Dictionary<VisualSlot, double> explicitSizes = new();

    /// <summary>
    /// Declara una sobrescritura explícita de color desde el manual de identidad
    /// del IDE. La clave es <c>"Slot"</c> o <c>"Slot|claveCanonica"</c>.
    /// </summary>
    public void SetColorOverride(VisualSlot slot, string colorKey, string? canonicalKey = null)
    {
        if (!IsValidThemeBrush(colorKey))
        {
            throw new ArgumentException("La clave de color no existe como SolidColorBrush en App.xaml: " + colorKey, nameof(colorKey));
        }

        explicitColors[OverrideKey(slot, canonicalKey)] = colorKey;
    }

    /// <summary>Declara una sobrescritura explícita de tamaño (DIP) desde el IDE.</summary>
    public void SetSizeOverride(VisualSlot slot, double sizeDip)
    {
        if (!double.IsFinite(sizeDip) || sizeDip <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeDip), "El tamaño debe ser un número positivo en DIP.");
        }

        explicitSizes[slot] = sizeDip;
    }

    /// <summary>Resuelve ícono, color y tamaño para un slot a partir del <c>Visual</c> del LSP.</summary>
    public ResolvedVisual Resolve(LspIconVisual? suggestion, string? category, VisualSlot slot)
    {
        FluentIconKind icon = FluentIconCatalog.TryParse(suggestion?.IconId, out FluentIconKind parsed)
            ? parsed
            : FallbackIcon;

        string colorKey = TryGetExplicitColor(slot, category, suggestion?.ColorKey, out string? explicitColor)
            ? explicitColor!
            : IsValidThemeBrush(suggestion?.ColorKey) ? suggestion!.ColorKey!
            : FallbackColorKey;

        double size = explicitSizes.TryGetValue(slot, out double forced)
            ? forced
            : suggestion?.SizeDip is > 0 ? suggestion.SizeDip.Value
            : suggestion?.RecommendedSizeDip is > 0 ? suggestion.RecommendedSizeDip.Value
            : IdeSizeFor(slot);

        if (suggestion?.MinSizeDip is > 0 && size < suggestion.MinSizeDip.Value)
        {
            size = suggestion.MinSizeDip.Value;
        }

        if (suggestion?.MaxSizeDip is > 0 && size > suggestion.MaxSizeDip.Value)
        {
            size = suggestion.MaxSizeDip.Value;
        }

        return new ResolvedVisual(icon, colorKey, size);
    }

    /// <summary>Obtiene el pincel de tema de una clave resuelta (o su fallback).</summary>
    public SolidColorBrush Brush(string colorKey) =>
        IsValidThemeBrush(colorKey) ? ThemeResources.Brush(colorKey) : ThemeResources.Brush(FallbackColorKey);

    private bool TryGetExplicitColor(VisualSlot slot, string? canonicalKey, string? fallbackKey, out string? colorKey)
    {
        if (!string.IsNullOrWhiteSpace(canonicalKey) &&
            explicitColors.TryGetValue(OverrideKey(slot, canonicalKey), out colorKey))
        {
            return true;
        }

        return explicitColors.TryGetValue(OverrideKey(slot, null), out colorKey);
    }

    private static string OverrideKey(VisualSlot slot, string? canonicalKey) =>
        canonicalKey is null ? slot.ToString() : slot + "|" + canonicalKey;

    private static bool IsValidThemeBrush(string? key) =>
        !string.IsNullOrWhiteSpace(key) &&
        Application.Current?.Resources.TryGetValue(key, out object? value) == true &&
        value is SolidColorBrush;

    private static double IdeSizeFor(VisualSlot slot) => slot switch
    {
        VisualSlot.ListItem => GetDouble("IntelliSenseItemIconSize", 16d),
        VisualSlot.CategoryChip => GetDouble("IntelliSenseChipIconSize", 12d),
        VisualSlot.QuickInfoHeader => GetDouble("IntelliSenseQuickInfoIconSize", 16d),
        VisualSlot.HoverHeader => GetDouble("HoverHeaderIconSize", 13d),
        _ => 16d,
    };

    private static double GetDouble(string key, double fallback) =>
        Application.Current?.Resources.TryGetValue(key, out object? value) == true && value is double size && size > 0
            ? size
            : fallback;
}
