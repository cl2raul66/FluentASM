namespace FluentASM.Core.Syntax;

/// <summary>
/// Nombres canónicos de las magnitudes físicas. Sensible a mayúsculas y minúsculas:
/// la superficie del lenguaje usa <c>bit</c>, <c>byte</c> y sus múltiplos
/// (<c>kiloBit</c>…<c>teraByte</c>) en minúscula.
/// </summary>
public static class MagnitudeNames
{
    /// <summary>
    /// Intenta interpretar una palabra como unidad de medida física válida.
    /// Solo acepta los nombres canónicos en minúscula; las formas legacy
    /// (<c>Bit</c>, <c>Byte</c>…) se diagnostican con <see cref="TryGetLegacySuggestion"/>.
    /// </summary>
    public static bool TryParse(string? text, out MagnitudeKind magnitude)
    {
        switch (text)
        {
            case "bit":
                magnitude = MagnitudeKind.Bit;
                return true;
            case "byte":
                magnitude = MagnitudeKind.Byte;
                return true;
            case "kiloBit":
                magnitude = MagnitudeKind.KiloBit;
                return true;
            case "megaBit":
                magnitude = MagnitudeKind.MegaBit;
                return true;
            case "gigaBit":
                magnitude = MagnitudeKind.GigaBit;
                return true;
            case "teraBit":
                magnitude = MagnitudeKind.TeraBit;
                return true;
            case "kiloByte":
                magnitude = MagnitudeKind.KiloByte;
                return true;
            case "megaByte":
                magnitude = MagnitudeKind.MegaByte;
                return true;
            case "gigaByte":
                magnitude = MagnitudeKind.GigaByte;
                return true;
            case "teraByte":
                magnitude = MagnitudeKind.TeraByte;
                return true;
            default:
                magnitude = MagnitudeKind.None;
                return false;
        }
    }

    /// <summary>Devuelve el nombre canónico en minúscula de una magnitud.</summary>
    public static string Canonical(MagnitudeKind magnitude) => magnitude switch
    {
        MagnitudeKind.Bit => "bit",
        MagnitudeKind.Byte => "byte",
        MagnitudeKind.KiloBit => "kiloBit",
        MagnitudeKind.MegaBit => "megaBit",
        MagnitudeKind.GigaBit => "gigaBit",
        MagnitudeKind.TeraBit => "teraBit",
        MagnitudeKind.KiloByte => "kiloByte",
        MagnitudeKind.MegaByte => "megaByte",
        MagnitudeKind.GigaByte => "gigaByte",
        MagnitudeKind.TeraByte => "teraByte",
        _ => string.Empty,
    };

    /// <summary>
    /// Obtiene el nombre canónico sugerido para una magnitud escrita con la
    /// forma legacy prohibida (<c>Bit</c>, <c>Byte</c>, <c>KiloByte</c>…).
    /// </summary>
    public static bool TryGetLegacySuggestion(string? text, out string suggestion)
    {
        suggestion = text switch
        {
            "Bit" => "bit",
            "Byte" => "byte",
            "KiloBit" => "kiloBit",
            "MegaBit" => "megaBit",
            "GigaBit" => "gigaBit",
            "TeraBit" => "teraBit",
            "KiloByte" => "kiloByte",
            "MegaByte" => "megaByte",
            "GigaByte" => "gigaByte",
            "TeraByte" => "teraByte",
            _ => string.Empty,
        };

        return suggestion.Length > 0;
    }
}