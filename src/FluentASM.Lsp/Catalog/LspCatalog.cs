using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using FluentASM.Core.Catalog;
using FluentASM.Lsp.Protocol;

namespace FluentASM.Lsp.Catalog;

/// <summary>
/// Catálogo LSP construido dinámicamente desde <see cref="LanguageCatalog"/> de FluentASM.Core.
/// Elimina todos los ítems legacy hardcodeados y proyecta directamente desde la fuente única de verdad.
/// </summary>
public static class LspCatalog
{
    private static readonly ImmutableArray<LspCompletionItem> AllItems;
    private static readonly ImmutableDictionary<string, LspCompletionItem> ItemsByLookup;

    static LspCatalog()
    {
        var items = ImmutableArray.CreateBuilder<LspCompletionItem>();

        foreach (var gpr in LanguageCatalog.Gprs) { AddRegister(items, gpr); }
        foreach (var port in LanguageCatalog.Ports) { AddPort(items, port); }
        foreach (var unit in LanguageCatalog.Units) { AddUnit(items, unit); }
        foreach (var flag in LanguageCatalog.Flags) { AddFlagMember(items, flag); }
        foreach (var alias in LanguageCatalog.FlagAliases) { AddFlagAlias(items, alias); }
        foreach (var verb in LanguageCatalog.Verbs) { AddVerb(items, verb); }
        foreach (var mag in LanguageCatalog.Magnitudes) { AddMagnitude(items, mag); }
        foreach (var fc in LanguageCatalog.FlowConstructors) { AddFlowConstructor(items, fc); }
        foreach (var dir in LanguageCatalog.Directives) { AddDirective(items, dir); }
        foreach (var ck in LanguageCatalog.ContextualKeywords) { AddContextualKeyword(items, ck); }
        foreach (var diag in LanguageCatalog.Diagnostics) { AddDiagnostic(items, diag); }
        foreach (var legacy in LanguageCatalog.LegacyNames) { AddLegacyName(items, legacy.Key, legacy.Value); }

        AllItems = items.ToImmutable();

        // FluentASM distingue mayúsculas y minúsculas. Un lookup insensible
        // podría mezclar símbolos canónicos exactos como `rflags`/`EFLAGS` o
        // `Rip` y devolver los metadatos de otro símbolo.
        var lookup = ImmutableDictionary.CreateBuilder<string, LspCompletionItem>(StringComparer.Ordinal);
        foreach (var item in AllItems)
        {
            // La primera proyección canónica conserva la etiqueta. Así el
            // registro `frf.adjust` no queda sustituido por su alias y las
            // magnitudes `bit`/`byte` no se mezclan con palabras contextuales.
            // Las proyecciones por categoría siguen disponibles para resolver
            // una ambigüedad explícita.
            lookup.TryAdd(item.Label, item);
            if (!string.IsNullOrEmpty(item.InsertText))
            {
                lookup.TryAdd(item.InsertText, item);
            }

            if (!string.IsNullOrEmpty(item.FilterText))
            {
                lookup.TryAdd(item.FilterText, item);
            }
        }
        ItemsByLookup = lookup.ToImmutable();
    }

    public static IReadOnlyList<LspCompletionItem> GetAllItems() => AllItems;

    public static bool TryGetItem(string name, out LspCompletionItem item) =>
        ItemsByLookup.TryGetValue(name, out item!);

    /// <summary>
    /// Busca un símbolo exacto por nombre y categoría canónica. Se usa cuando
    /// dos catálogos distintos comparten una etiqueta (por ejemplo, una
    /// magnitud y una palabra contextual) y cada uno necesita sus metadatos.
    /// </summary>
    public static bool TryGetItem(
        string name,
        string category,
        out LspCompletionItem item)
    {
        foreach (LspCompletionItem candidate in AllItems)
        {
            if (string.Equals(candidate.Label, name, StringComparison.Ordinal) &&
                string.Equals(candidate.Metadata?.Category, category, StringComparison.Ordinal))
            {
                item = candidate;
                return true;
            }
        }

        item = null!;
        return false;
    }

    private static string GetViewSortText(string suffix) => suffix switch
    {
        ":32" => "02",
        ":16" => "03",
        ":8" => "03",
        ":8..15" => "04",
        ":64" => "05",
        _ => "06"
    };

    private static void AddRegister(ImmutableArray<LspCompletionItem>.Builder items, GprDescriptor gpr)
    {
        var detailBase = "Registro x64 de 64 bits [gpr" + gpr.Index + "]";
        var views = gpr.ValidViews
            .Select(view => view.Suffix.Length == 0 ? gpr.Name + ":64" : gpr.Name + view.Suffix);
        var docBase = "### `" + gpr.Name + "` (Registro General x64)\n\n" + gpr.Role + ".\n\n- **Tamaño:** 64 bits (QWord)\n- **Porciones:** `" + string.Join("`, `", views) + "`";

        var baseMeta = new FluentItemMetadata(
            Category: "Registros",
            Signature: gpr.Name + ": QWord",
            Description: gpr.Role,
            Inputs: "Ninguno",
            Modifies: gpr.Name + " (64 bits)",
            Returns: "Celda de registro",
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: gpr.Name,
            Kind: CompletionItemKind.Variable,
            Detail: detailBase,
            Documentation: MarkupContent.Markdown(docBase),
            InsertText: gpr.Name,
            FilterText: gpr.Name,
            SortText: "01_" + gpr.Name,
            Metadata: baseMeta));

        foreach (var view in LanguageCatalog.Gprs.First(g => g.Name == gpr.Name).ValidViews)
        {
            var suffix = view.Suffix.Length == 0 ? ":64" : view.Suffix;
            var label = gpr.Name + suffix;
            var meta = new FluentItemMetadata(
                Category: "Registros",
                Signature: label + ": " + view.Bits + " bits",
                Description: view.Effect,
                Inputs: gpr.Name,
                Modifies: gpr.Name + " (" + view.Bits + " bits)",
                Returns: "Porción " + view.Bits + " bits",
                FlagsAffected: "Ninguna");

            items.Add(new LspCompletionItem(
                Label: label,
                Kind: CompletionItemKind.Field,
                Detail: view.Name,
                Documentation: MarkupContent.Markdown(view.Effect),
                InsertText: label,
                FilterText: label,
                SortText: GetViewSortText(suffix) + "_" + gpr.Name,
                Metadata: meta));
        }
    }

    /// <summary>
    /// Ítem de un puerto del catálogo de E/S con su dirección, ancho físico y
    /// modo de uso (directo en <c>address</c> o solo vía <c>gpr2:16</c>). Se
    /// proyecta antes que los miembros de la unidad <c>port</c> para que el
    /// lookup conserve estos metadatos enriquecidos.
    /// </summary>
    private static void AddPort(ImmutableArray<LspCompletionItem>.Builder items, PortDescriptor port)
    {
        string usage = port.SupportsDirectAddress
            ? "Admite 'address' directo en port.outputIO/port.inputIO (inmediato imm8); su dirección también se carga en un gpr con copy."
            : "Su dirección no cabe en imm8: cárguela con 'gpr2.copy(" + port.CanonicalName + ")" + "' y use 'address gpr2:16'.";

        var doc = "Puerto E/S `" + port.CanonicalName + "`.\n\n"
            + "- **Dirección:** `" + port.AddressHex + "`\n"
            + "- **Ancho físico:** `" + port.WidthDisplay + "`\n"
            + "- **Uso:** " + usage + "\n"
            + "- **Hardware:** " + port.Description;

        var meta = new FluentItemMetadata(
            Category: "Puertos",
            Signature: port.CanonicalName + ": " + port.AddressHex + " (" + port.WidthDisplay + ")",
            Description: port.Description,
            Inputs: "Catálogo fijo de E/S",
            Modifies: "Lectura",
            Returns: "Dirección " + port.AddressHex,
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: port.CanonicalName,
            Kind: CompletionItemKind.Field,
            Detail: port.AddressHex + " · " + port.WidthDisplay + " · " + port.Description,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: port.CanonicalName,
            FilterText: port.CanonicalName,
            SortText: "03_port_" + port.Name,
            Metadata: meta));
    }

    private static void AddUnit(ImmutableArray<LspCompletionItem>.Builder items, UnitDescriptor unit)
    {
        var kind = unit.IsGpr ? CompletionItemKind.Variable : CompletionItemKind.Field;
        var detail = unit.Description;

        var doc = unit.Description;
        var meta = new FluentItemMetadata(
            Category: "Registros",
            Signature: unit.Name + ": " + detail,
            Description: detail,
            Inputs: string.Join(", ", unit.Members),
            Modifies: unit.Name,
            Returns: unit.Name,
            FlagsAffected: "Ninguna");

        var item = new LspCompletionItem(
            Label: unit.Name,
            Kind: kind,
            Detail: detail,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: unit.Name,
            FilterText: unit.Name,
            SortText: "02_" + unit.Name,
            Metadata: meta);

        items.Add(item);

        foreach (var member in unit.Members)
        {
            var memMeta = new FluentItemMetadata(
                Category: "Registros",
                Signature: unit.Name + "." + member,
                Description: "Acceso al miembro `" + member + "` de `" + unit.Name + "`.",
                Inputs: unit.Name,
                Modifies: "Lectura",
                Returns: member,
                FlagsAffected: "Ninguna");

            items.Add(new LspCompletionItem(
                Label: unit.Name + "." + member,
                Kind: CompletionItemKind.Field,
                Detail: "Miembro " + member + " de " + unit.Name,
                Documentation: MarkupContent.Markdown("Miembro `" + member + "` de la unidad `" + unit.Name + "`."),
                InsertText: unit.Name + "." + member,
                FilterText: unit.Name + "." + member,
                SortText: "03_" + unit.Name + "_" + member,
                Metadata: memMeta));
        }
    }

    private static void AddFlagMember(ImmutableArray<LspCompletionItem>.Builder items, FlagDescriptor flag)
    {
        var doc = flag.PhysicalMeaning;
        var meta = new FluentItemMetadata(
            Category: "Registros",
            Signature: "frf." + flag.Name + ": bit",
            Description: flag.PhysicalMeaning,
            Inputs: "ALU status",
            Modifies: "Lectura",
            Returns: "bit (0 o 1)",
            FlagsAffected: "Lectura");

        items.Add(new LspCompletionItem(
            Label: "frf." + flag.Name,
            Kind: CompletionItemKind.Field,
            Detail: flag.PhysicalMeaning,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: "frf." + flag.Name,
            FilterText: "frf." + flag.Name,
            SortText: "04_frf." + flag.Name,
            Metadata: meta));
    }

    private static void AddFlagAlias(ImmutableArray<LspCompletionItem>.Builder items, FlagAliasDescriptor alias)
    {
        var doc = "Alias legible: `" + alias.CanonicalForm + "`\n\nBits evaluados: " + alias.BitsEvaluated;
        var meta = new FluentItemMetadata(
            Category: "Registros",
            Signature: "frf." + alias.Alias + " (" + alias.CanonicalForm + ")",
            Description: "Alias legible para `" + alias.CanonicalForm + "`." + "\n\nBits evaluados: " + alias.BitsEvaluated,
            Inputs: "ALU status",
            Modifies: "Lectura",
            Returns: "bit (0 o 1)",
            FlagsAffected: "Lectura");

        items.Add(new LspCompletionItem(
            Label: "frf." + alias.Alias,
            Kind: CompletionItemKind.Field,
            Detail: "Alias legible para " + alias.CanonicalForm,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: "frf." + alias.Alias,
            FilterText: "frf." + alias.Alias,
            SortText: "05_" + alias.Alias,
            Metadata: meta));
    }

    private static void AddVerb(ImmutableArray<LspCompletionItem>.Builder items, VerbDescriptor verb)
    {
        var receivers = string.Join(", ", verb.Receivers);
        var flagsAffected = verb.FlagsAffected == "Ninguna" ? "Ninguna" : verb.FlagsAffected;

        // La fila de banderas se omite cuando el descriptor no la declara
        // (tarjeta sin relleno, Decisión 0033).
        string doc = verb.SemanticDescription
            + "\n\n**Firma:** `" + verb.Signature + "`"
            + "\n\n**Receptores:** " + receivers
            + "\n\n**Argumentos:** " + verb.MinArguments + ".." + verb.MaxArguments
            + (string.IsNullOrWhiteSpace(flagsAffected)
                ? string.Empty
                : "\n\n**Banderas afectadas:** " + flagsAffected);

        var meta = new FluentItemMetadata(
            Category: "Verbos",
            Signature: verb.Signature,
            Description: verb.SemanticDescription,
            Inputs: string.Join(", ", verb.Inputs),
            Modifies: string.Join(", ", verb.Modifies),
            Returns: verb.Returns,
            FlagsAffected: flagsAffected);

        items.Add(new LspCompletionItem(
            Label: verb.Name + "($0)",
            Kind: CompletionItemKind.Method,
            Detail: verb.Description,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: verb.Name + "($0)",
            FilterText: verb.Name,
            SortText: "10_" + verb.Name,
            Metadata: meta));
    }

    private static void AddMagnitude(ImmutableArray<LspCompletionItem>.Builder items, MagnitudeDescriptor mag)
    {
        var doc = mag.Description + "\n\nSintaxis: `" + mag.Syntax + "`\n\nContexto: " + mag.UsageContext;
        var meta = new FluentItemMetadata(
            Category: "Magnitudes",
            Signature: mag.Syntax,
            Description: mag.Description,
            Inputs: "Valor numérico N",
            Modifies: "Tipo de operando",
            Returns: "Literal tipado",
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: mag.Name,
            Kind: CompletionItemKind.Keyword,
            Detail: mag.Description,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: mag.Name + ":N",
            FilterText: mag.Name,
            SortText: "30_" + mag.Name,
            Metadata: meta));
    }

    private static void AddFlowConstructor(ImmutableArray<LspCompletionItem>.Builder items, FlowConstructorDescriptor fc)
    {
        var doc = fc.Description + "\n\nSintaxis: `" + fc.Syntax + "`\n\n" + fc.SemanticDescription;
        var meta = new FluentItemMetadata(
            Category: "Flujo",
            Signature: fc.Syntax,
            Description: fc.SemanticDescription,
            Inputs: "Constructor fluido",
            Modifies: "Estructura del programa",
            Returns: "Programa completo",
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: fc.Name,
            Kind: CompletionItemKind.Keyword,
            Detail: fc.Description,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: fc.Name,
            FilterText: fc.Name,
            SortText: "40_" + fc.Name,
            Metadata: meta));
    }

    private static void AddDirective(ImmutableArray<LspCompletionItem>.Builder items, DirectiveDescriptor dir)
    {
        // La tarjeta Quick Info del IDE pinta Detail/Documentation como texto
        // plano: sin backticks ni Markdown, sin repetir la descripción en los
        // tres campos y con una única firma (la sintaxis canónica).
        var doc = "Contexto: " + dir.Context + "\n\nSintaxis: " + dir.Syntax;
        var meta = new FluentItemMetadata(
            Category: "Directivas",
            Signature: dir.Syntax,
            Description: dir.Description,
            Inputs: "Según sintaxis",
            Modifies: "Estructura del programa",
            Returns: "Símbolo configurado",
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: dir.Name,
            Kind: CompletionItemKind.Keyword,
            Detail: dir.Description,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: dir.Name,
            FilterText: dir.Name,
            SortText: "45_" + dir.Name,
            Metadata: meta));
    }

    private static void AddContextualKeyword(ImmutableArray<LspCompletionItem>.Builder items, ContextualKeywordDescriptor ck)
    {
        var doc = ck.Description + "\n\nSintaxis: `" + ck.Syntax + "`\n\n" + ck.Usage;
        var meta = new FluentItemMetadata(
            Category: "Contexto",
            Signature: ck.Syntax,
            Description: ck.Description,
            Inputs: "Según contexto",
            Modifies: "Según uso",
            Returns: "Según uso",
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: ck.Name,
            Kind: CompletionItemKind.Keyword,
            Detail: ck.Description,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: ck.Name,
            FilterText: ck.Name,
            SortText: "50_" + ck.Name,
            Metadata: meta));
    }

    private static void AddDiagnostic(ImmutableArray<LspCompletionItem>.Builder items, DiagnosticDescriptor diag)
    {
        var doc = "**Código:** `" + diag.Code + "`\n\n**Mensaje:** " + diag.Message + "\n\n**Severidad:** " + diag.Severity + "\n\n**Categoría:** " + diag.Category;
        var meta = new FluentItemMetadata(
            Category: "Diagnósticos",
            Signature: diag.Code + ": " + diag.Message,
            Description: diag.Message,
            Inputs: "N/A",
            Modifies: "N/A",
            Returns: "Código de diagnóstico",
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: diag.Code,
            Kind: CompletionItemKind.Keyword,
            Detail: diag.Message,
            Documentation: MarkupContent.Markdown(doc),
            InsertText: diag.Code,
            FilterText: diag.Code,
            SortText: "60_" + diag.Code,
            Metadata: meta));
    }

    private static void AddLegacyName(ImmutableArray<LspCompletionItem>.Builder items, string legacy, string canonical)
    {
        var doc = "`" + legacy + "` es un nombre legacy **prohibido** (FASM3012).\n\nUse el nombre canónico: `" + canonical + "`.";
        var meta = new FluentItemMetadata(
            Category: "Legacy (prohibido)",
            Signature: legacy + " -> " + canonical,
            Description: "Nombre legacy prohibido. Use `" + canonical + "`.",
            Inputs: "N/A",
            Modifies: "N/A",
            Returns: "Sugerencia de corrección",
            FlagsAffected: "Ninguna");

        items.Add(new LspCompletionItem(
            Label: legacy,
            Kind: CompletionItemKind.Keyword,
            Detail: "Nombre legacy -> use `" + canonical + "`",
            Documentation: MarkupContent.Markdown(doc),
            InsertText: canonical,
            FilterText: legacy,
            SortText: "99_" + legacy,
            Metadata: meta));
    }
}