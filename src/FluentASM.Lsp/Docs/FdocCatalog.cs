using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentASM.Core.Catalog;
using FluentASM.Lsp.Protocol;

namespace FluentASM.Lsp.Docs;

/// <summary>
/// Entrada de documentación de una clave canónica en <c>fasm.&lt;lang&gt;.fdoc.json</c>.
/// Los campos vacíos se omiten al formatear (Decisión 0033: sin textos de relleno).
/// </summary>
public sealed record FdocEntry(
    string Summary,
    string Physics,
    string Syntax,
    IReadOnlyList<string> Examples,
    IReadOnlyList<string> SeeAlso,
    LspIconVisual? Visual = null);

/// <summary>
/// Índice en memoria de la documentación multilingüe del lenguaje.
/// Carga una sola vez <c>fasm.&lt;lang&gt;.fdoc.json</c> y el archivo de respaldo al
/// iniciar <see cref="ILanguageService"/>; resuelve cualquier clave canónica en O(1).
/// </summary>
/// <remarks>
/// El idioma activo se deduce de <see cref="CultureInfo.CurrentUICulture"/> (es/en;
/// cualquier otro idioma cae a <c>en</c>). Si falta una clave en el idioma activo se
/// resuelve clave por clave desde el archivo de respaldo declarado por el propio JSON.
/// Los archivos se incrustan como recursos en <c>FluentASM.Lsp</c> para que viajen con
/// el ensamblado, y admiten sobreescritura desde un directorio externo.
/// </remarks>
public sealed class FdocCatalog
{
    public const string SpanishLocale = "es";
    public const string EnglishLocale = "en";
    public const int SupportedSchemaVersion = 1;

    private const string ResourcePrefix = "FluentASM.Lsp.Docs.";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = false,
    };

    private readonly Dictionary<string, FdocEntry> primaryEntries;
    private readonly Dictionary<string, FdocEntry> fallbackEntries;
    private readonly Dictionary<string, string> entryLocales;

    /// <summary>Idioma principal seleccionado (es o en).</summary>
    public string Locale { get; }

    /// <summary>Idioma de respaldo para claves ausentes en <see cref="Locale"/>.</summary>
    public string FallbackLocale { get; }

    /// <summary>
    /// Crea el índice resolviendo el idioma del sistema operativo. Los parámetros
    /// permiten fijar un idioma o directorio de documentación alternativos.
    /// </summary>
    public FdocCatalog(string? locale = null, string? docsDirectory = null)
    {
        string requested = string.IsNullOrWhiteSpace(locale)
            ? ResolveLocaleFromOS()
            : locale.Trim().ToLowerInvariant();

        Locale = requested is SpanishLocale or EnglishLocale ? requested : EnglishLocale;

        FdocDocument primary = LoadDocument(Locale, docsDirectory);
        string declaredFallback = primary.FallbackLocale ?? string.Empty;
        FallbackLocale = declaredFallback is SpanishLocale or EnglishLocale && declaredFallback != Locale
            ? declaredFallback
            : (Locale == EnglishLocale ? SpanishLocale : EnglishLocale);

        primaryEntries = ToDictionary(primary, Locale);
        try
        {
            FdocDocument fallback = LoadDocument(FallbackLocale, docsDirectory);
            fallbackEntries = ToDictionary(fallback, FallbackLocale);
        }
        catch (InvalidDataException)
        {
            // Un fallo en el respaldo no impide servir el idioma principal.
            fallbackEntries = new Dictionary<string, FdocEntry>(StringComparer.Ordinal);
        }

        entryLocales = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string key in fallbackEntries.Keys)
        {
            entryLocales[key] = FallbackLocale;
        }

        foreach (string key in primaryEntries.Keys)
        {
            entryLocales[key] = Locale;
        }
    }

    /// <summary>
    /// Idioma de la interfaz del sistema operativo reducido a los soportados por v1.
    /// Cualquier idioma distinto de español o inglés selecciona <c>en</c>.
    /// </summary>
    public static string ResolveLocaleFromOS()
    {
        string twoLetter = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return string.Equals(twoLetter, SpanishLocale, StringComparison.OrdinalIgnoreCase)
            ? SpanishLocale
            : EnglishLocale;
    }

    /// <summary>Busca una clave canónica en el idioma activo o en el de respaldo, en O(1).</summary>
    public bool TryGet(string canonicalKey, [NotNullWhen(true)] out FdocEntry? entry)
    {
        ArgumentNullException.ThrowIfNull(canonicalKey);
        return primaryEntries.TryGetValue(canonicalKey, out entry)
            || fallbackEntries.TryGetValue(canonicalKey, out entry);
    }

    /// <summary>Devuelve la entrada de una clave canónica, o <c>null</c> si no existe.</summary>
    public FdocEntry? Get(string canonicalKey) =>
        TryGet(canonicalKey, out FdocEntry? entry) ? entry : null;

    /// <summary>Devuelve la tarjeta estructurada de una clave canónica, o <c>null</c> si no existe.</summary>
    public FdocCard? GetCard(string canonicalKey) =>
        TryGetCard(canonicalKey, out FdocCard? card) ? card : null;

    /// <summary>
    /// Devuelve el resumen breve de una clave canónica, o <c>null</c> si no existe.
    /// </summary>
    public string? GetSummary(string canonicalKey) =>
        TryGet(canonicalKey, out FdocEntry? entry) && !string.IsNullOrWhiteSpace(entry.Summary)
            ? entry.Summary
            : null;

    /// <summary>
    /// Formatea la documentación de una clave canónica respetando la Decisión 0033:
    /// solo se emiten los campos con contenido, sin filas de relleno ni textos vacíos.
    /// Devuelve cadena vacía si la clave no existe.
    /// </summary>
    public string Format(string canonicalKey)
    {
        if (!TryGet(canonicalKey, out FdocEntry? entry))
        {
            return string.Empty;
        }

        string entryLocale = entryLocales.TryGetValue(canonicalKey, out string? found)
            ? found
            : Locale;
        return Format(entry, canonicalKey, entryLocale);
    }

    /// <summary>Formatea una entrada con las etiquetas del idioma activo.</summary>
    public string Format(FdocEntry entry) => Format(entry, null, Locale);

    /// <summary>
    /// Obtiene la tarjeta estructurada de una clave canónica, con las etiquetas
    /// de sección localizadas en el idioma de la entrada resuelta. Los campos
    /// vacíos se dejan en <c>null</c> o lista vacía (Decisión 0033).
    /// </summary>
    public bool TryGetCard(string canonicalKey, [NotNullWhen(true)] out FdocCard? card)
    {
        if (!TryGet(canonicalKey, out FdocEntry? entry))
        {
            card = null;
            return false;
        }

        string labelsLocale = entryLocales.TryGetValue(canonicalKey, out string? found)
            ? found
            : Locale;
        bool spanish = string.Equals(labelsLocale, SpanishLocale, StringComparison.Ordinal);

        var examples = entry.Examples
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .ToArray();
        var seeAlso = entry.SeeAlso
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim())
            .ToArray();

        card = new FdocCard(
            Key: canonicalKey,
            Category: FdocKeys.CategoryFor(canonicalKey) ?? string.Empty,
            Summary: entry.Summary.Trim(),
            Physics: string.IsNullOrWhiteSpace(entry.Physics) ? null : entry.Physics.Trim(),
            Syntax: string.IsNullOrWhiteSpace(entry.Syntax) ? null : entry.Syntax.Trim(),
            Examples: examples.Length > 0 ? examples : null,
            SeeAlso: seeAlso.Length > 0 ? seeAlso : null,
            PhysicsLabel: spanish ? "Física" : "Physics",
            SyntaxLabel: spanish ? "Sintaxis" : "Syntax",
            ExamplesLabel: spanish ? "Ejemplos" : "Examples",
            SeeAlsoLabel: spanish ? "Ver también" : "See also",
            Visual: entry.Visual);
        return true;
    }

    /// <summary>
    /// Valida las claves cargadas contra <see cref="LanguageCatalog"/>. Devuelve una
    /// lista vacía cuando todas las claves son canónicas y corresponden a símbolos
    /// conocidos; base para el compilador de <c>fasm.fdoc</c> de Fase 4.
    /// </summary>
    public IReadOnlyList<string> ValidateAgainstCatalog()
    {
        var problems = new List<string>();
        foreach (string key in primaryEntries.Keys.Concat(fallbackEntries.Keys).Distinct(StringComparer.Ordinal))
        {
            if (!IsKnownKey(key))
            {
                problems.Add("Clave canónica desconocida en LanguageCatalog: " + key);
            }

            bool inPrimary = primaryEntries.TryGetValue(key, out FdocEntry? primary);
            bool inFallback = fallbackEntries.TryGetValue(key, out FdocEntry? fallback);
            if (inPrimary && inFallback && primary!.Visual != fallback!.Visual)
            {
                problems.Add("Visual divergente entre idiomas para la clave: " + key);
            }
        }

        return problems;
    }

    private static string Format(FdocEntry entry, string? title, string labelsLocale)
    {
        bool spanish = string.Equals(labelsLocale, SpanishLocale, StringComparison.Ordinal);
        string physicsLabel = spanish ? "Física" : "Physics";
        string syntaxLabel = spanish ? "Sintaxis" : "Syntax";
        string examplesLabel = spanish ? "Ejemplos" : "Examples";
        string seeAlsoLabel = spanish ? "Ver también" : "See also";

        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(title))
        {
            builder.Append("**").Append(title).Append("**\n\n");
        }

        if (!string.IsNullOrWhiteSpace(entry.Summary))
        {
            builder.Append(entry.Summary.Trim());
        }

        AppendField(builder, physicsLabel, entry.Physics);
        AppendField(builder, syntaxLabel, entry.Syntax);
        AppendList(builder, examplesLabel, entry.Examples, quote: true);
        AppendList(builder, seeAlsoLabel, entry.SeeAlso, quote: true);

        return builder.ToString().TrimEnd();
    }

    private static void AppendField(StringBuilder builder, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append("\n\n");
        }

        builder.Append("- **").Append(label).Append(":** ").Append(value.Trim());
    }

    private static void AppendList(StringBuilder builder, string label, IReadOnlyList<string>? items, bool quote)
    {
        if (items is null)
        {
            return;
        }

        var nonEmpty = items
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => quote ? "`" + item.Trim() + "`" : item.Trim())
            .ToArray();
        if (nonEmpty.Length == 0)
        {
            return;
        }

        if (builder.Length > 0)
        {
            builder.Append("\n\n");
        }

        builder.Append("- **").Append(label).Append(":**\n")
            .Append(string.Join("\n", nonEmpty.Select(item => "  " + item)));
    }

    private static FdocDocument LoadDocument(string locale, string? docsDirectory)
    {
        string fileName = "fasm." + locale + ".fdoc.json";
        string? json = ReadFromDirectory(docsDirectory, fileName)
            ?? ReadFromResource(fileName)
            ?? ReadFromDirectory(Path.Combine(AppContext.BaseDirectory, "Docs"), fileName);

        if (json is null)
        {
            throw new InvalidDataException("No se encontró el catálogo de documentación " + fileName + ".");
        }

        FdocDocument? document;
        try
        {
            document = JsonSerializer.Deserialize<FdocDocument>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("JSON inválido en " + fileName + ": " + ex.Message, ex);
        }

        if (document is null || document.SchemaVersion != SupportedSchemaVersion ||
            !string.Equals(document.Locale, locale, StringComparison.Ordinal) ||
            document.Entries is null)
        {
            throw new InvalidDataException("Esquema o locale inválido en " + fileName + " (se esperaba schemaVersion 1 y locale '" + locale + "').");
        }

        if (document.FallbackLocale is null)
        {
            throw new InvalidDataException("Falta fallbackLocale en " + fileName + ".");
        }

        return document;
    }

    private static string? ReadFromDirectory(string? directory, string fileName)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        string path = Path.Combine(directory, fileName);
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
    }

    private static string? ReadFromResource(string fileName)
    {
        Assembly assembly = typeof(FdocCatalog).Assembly;
        using Stream? stream = assembly.GetManifestResourceStream(ResourcePrefix + fileName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static Dictionary<string, FdocEntry> ToDictionary(FdocDocument document, string locale)
    {
        Dictionary<string, FdocEntryDto?> source = document.Entries
            ?? throw new InvalidDataException("Falta 'entries' en fasm." + locale + ".fdoc.json.");

        var entries = new Dictionary<string, FdocEntry>(StringComparer.Ordinal);
        foreach (var pair in source)
        {
            string key = pair.Key;
            FdocEntryDto? dto = pair.Value;
            if (string.IsNullOrWhiteSpace(key) || !FdocKeys.IsCanonical(key))
            {
                throw new InvalidDataException("Clave no canónica en fasm." + locale + ".fdoc.json: '" + key + "'.");
            }

            if (dto is null || string.IsNullOrWhiteSpace(dto.Summary))
            {
                throw new InvalidDataException("Entrada sin summary en fasm." + locale + ".fdoc.json: '" + key + "'.");
            }

            entries[key] = new FdocEntry(
                Summary: dto.Summary,
                Physics: dto.Physics ?? string.Empty,
                Syntax: dto.Syntax ?? string.Empty,
                Examples: dto.Examples ?? [],
                SeeAlso: dto.SeeAlso ?? [],
                Visual: ToVisual(dto.Visual, key, locale));
        }

        return entries;
    }

    /// <summary>
    /// Convierte el bloque opcional <c>visual</c> de <c>fdoc.json</c> al contrato del
    /// protocolo, validando los tamaños y rechazando colores literales.
    /// </summary>
    private static LspIconVisual? ToVisual(FdocVisualDto? dto, string key, string locale)
    {
        if (dto is null)
        {
            return null;
        }

        string context = "fasm." + locale + ".fdoc.json: '" + key + "'";
        if (string.IsNullOrWhiteSpace(dto.IconId) ||
            !dto.IconId.StartsWith("ic_fluent_", StringComparison.Ordinal) ||
            !dto.IconId.EndsWith("_20_regular", StringComparison.Ordinal))
        {
            throw new InvalidDataException("iconId inválido (" + dto.IconId + ") en " + context);
        }

        if (dto.ColorKey is { Length: > 0 } colorKey &&
            (colorKey.Contains('#') || colorKey.StartsWith("0x", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("colorKey debe ser una clave de App.xaml, no un hexadecimal, en " + context);
        }

        double? min = ValidateDip(dto.MinSizeDip, "minSizeDip", context);
        double? max = ValidateDip(dto.MaxSizeDip, "maxSizeDip", context);
        if (min is > 0 && max is > 0 && min > max)
        {
            throw new InvalidDataException("minSizeDip supera maxSizeDip en " + context);
        }

        return new LspIconVisual(
            IconId: dto.IconId,
            ColorKey: string.IsNullOrWhiteSpace(dto.ColorKey) ? null : dto.ColorKey,
            SizeDip: ValidateDip(dto.SizeDip, "sizeDip", context)
                ?? ValidateDip(dto.RecommendedSizeDip, "recommendedSizeDip", context),
            MinSizeDip: min,
            MaxSizeDip: max,
            RecommendedSizeDip: ValidateDip(dto.RecommendedSizeDip, "recommendedSizeDip", context));
    }

    private static double? ValidateDip(double? value, string field, string context)
    {
        if (value is null)
        {
            return null;
        }

        if (!double.IsFinite(value.Value) || value.Value <= 0)
        {
            throw new InvalidDataException(field + " debe ser un número positivo en " + context);
        }

        return value.Value;
    }

    private static bool IsKnownKey(string key)
    {
        int dot = key.IndexOf('.');
        if (dot < 0)
        {
            return false;
        }

        string prefix = key[..dot];
        string suffix = key[(dot + 1)..];
        return prefix switch
        {
            "verb" => LanguageCatalog.Verbs.Any(verb => verb.Name == suffix),
            "reg" => IsKnownRegister(suffix),
            "unit" => LanguageCatalog.Units.Any(unit => unit.Name == suffix) || suffix == "ipr.current",
            "flag" => IsKnownFlag(suffix),
            "port" => LanguageCatalog.Ports.Any(port => port.Name == suffix),
            "diag" => LanguageCatalog.Diagnostics.Any(diag => diag.Code == suffix),
            _ => false,
        };
    }

    private static bool IsKnownRegister(string suffix)
    {
        int colon = suffix.IndexOf(':');
        string name = colon < 0 ? suffix : suffix[..colon];
        GprDescriptor? gpr = LanguageCatalog.Gprs.FirstOrDefault(candidate => candidate.Name == name);
        if (gpr is null)
        {
            return false;
        }

        if (colon < 0)
        {
            return true;
        }

        string view = suffix[colon..];
        return gpr.ValidViews.Any(candidate => candidate.Suffix == view);
    }

    private static bool IsKnownFlag(string suffix)
    {
        if (!suffix.StartsWith("frf.", StringComparison.Ordinal))
        {
            return false;
        }

        string name = suffix["frf.".Length..];
        return LanguageCatalog.Flags.Any(flag => flag.Name == name)
            || LanguageCatalog.FlagAliases.Any(alias => alias.Alias == name);
    }

    private sealed class FdocDocument
    {
        [JsonPropertyName("$schema")]
        public string? Schema { get; set; }

        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; }

        [JsonPropertyName("locale")]
        public string? Locale { get; set; }

        [JsonPropertyName("fallbackLocale")]
        public string? FallbackLocale { get; set; }

        [JsonPropertyName("entries")]
        public Dictionary<string, FdocEntryDto?>? Entries { get; set; }
    }

    private sealed class FdocEntryDto
    {
        [JsonPropertyName("summary")]
        public string? Summary { get; set; }

        [JsonPropertyName("physics")]
        public string? Physics { get; set; }

        [JsonPropertyName("syntax")]
        public string? Syntax { get; set; }

        [JsonPropertyName("examples")]
        public List<string>? Examples { get; set; }

        [JsonPropertyName("seeAlso")]
        public List<string>? SeeAlso { get; set; }

        [JsonPropertyName("visual")]
        public FdocVisualDto? Visual { get; set; }
    }

    private sealed class FdocVisualDto
    {
        [JsonPropertyName("iconId")]
        public string? IconId { get; set; }

        [JsonPropertyName("colorKey")]
        public string? ColorKey { get; set; }

        [JsonPropertyName("sizeDip")]
        public double? SizeDip { get; set; }

        [JsonPropertyName("recommendedSizeDip")]
        public double? RecommendedSizeDip { get; set; }

        [JsonPropertyName("minSizeDip")]
        public double? MinSizeDip { get; set; }

        [JsonPropertyName("maxSizeDip")]
        public double? MaxSizeDip { get; set; }
    }
}

/// <summary>
/// Proyección entre símbolos del catálogo LSP y claves canónicas de <c>fdoc.json</c>.
/// Las claves son independientes del idioma y estables en Git.
/// </summary>
public static class FdocKeys
{
    public static string ForVerb(string name) => "verb." + name;
    public static string ForRegister(string name) => name.StartsWith("reg.", StringComparison.Ordinal) ? name : "reg." + name;
    public static string ForUnit(string name) => name.StartsWith("unit.", StringComparison.Ordinal) ? name : "unit." + name;
    public static string ForFlag(string name) =>
        name.StartsWith("flag.", StringComparison.Ordinal) ? name :
        name.StartsWith("frf.", StringComparison.Ordinal) ? "flag." + name : "flag.frf." + name;
    public static string ForPort(string name) => name.StartsWith("port.", StringComparison.Ordinal) ? name : "port." + name;
    public static string ForDiagnostic(string code) => "diag." + code;

    /// <summary>Categoría canónica de una clave <c>fdoc.json</c> para filtrado en el IDE.</summary>
    public static string? CategoryFor(string canonicalKey)
    {
        int dot = canonicalKey.IndexOf('.');
        if (dot < 0)
        {
            return null;
        }

        return canonicalKey[..dot] switch
        {
            "verb" => "Verbos",
            "reg" or "unit" => "Registros",
            "flag" => "Banderas",
            "port" => "Puertos",
            "diag" => "Diagnósticos",
            _ => null,
        };
    }

    /// <summary>Indica si una clave respeta los prefijos canónicos de v1.</summary>
    public static bool IsCanonical(string key)
    {
        int dot = key.IndexOf('.');
        if (dot <= 0 || dot == key.Length - 1)
        {
            return false;
        }

        return key[..dot] is "verb" or "reg" or "unit" or "flag" or "port" or "diag";
    }

    /// <summary>Resuelve la clave canónica de un ítem de completado del catálogo LSP.</summary>
    public static string? ForCompletionItem(LspCompletionItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return ForLabel(item.Label, item.Metadata?.Category);
    }

    /// <summary>Resuelve la clave canónica a partir de la etiqueta y categoría LSP.</summary>
    public static string? ForLabel(string label, string? category)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        return category switch
        {
            "Verbos" => ForVerb(TrimInvocation(label)),
            "Puertos" => ForPort(label),
            "Diagnósticos" => ForDiagnostic(label),
            "Registros" => ForRegisterOrUnitOrFlag(label),
            _ => null,
        };
    }

    private static string TrimInvocation(string label)
    {
        int paren = label.IndexOf('(');
        return paren >= 0 ? label[..paren] : label;
    }

    private static string? ForRegisterOrUnitOrFlag(string label)
    {
        if (label.StartsWith("gpr", StringComparison.Ordinal))
        {
            return ForRegister(label);
        }

        if (label.StartsWith("frf.", StringComparison.Ordinal))
        {
            return ForFlag(label);
        }

        if (label == "ipr.current")
        {
            return ForUnit("ipr");
        }

        return label is "frf" or "ipr" or "Stack" or "cpu" or "port"
            ? ForUnit(label)
            : null;
    }
}
