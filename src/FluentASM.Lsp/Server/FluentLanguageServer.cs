using FluentASM.Core.Catalog;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Semantics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;
using FluentASM.Lsp.Catalog;
using FluentASM.Lsp.Completion;
using FluentASM.Lsp.Diagnostics;
using FluentASM.Lsp.Docs;
using FluentASM.Lsp.Formatting;
using FluentASM.Lsp.Protocol;
using Microsoft.Extensions.Logging;
using CoreTextSpan = FluentASM.Core.Diagnostics.TextSpan;

namespace FluentASM.Lsp.Server;

/// <summary>
/// Servidor de lenguaje en memoria para FluentASM según el estándar LSP.
/// Implementa validación semántica, autocompletado contextual con metadatos,
/// inspección hover, resaltado y extracción de símbolos de documento.
/// </summary>
/// <remarks>
/// Todos los servicios se apoyan en el mismo <see cref="DocumentStore"/>: el
/// pipeline de análisis se ejecuta una sola vez por versión y se reutiliza en
/// diagnósticos, resaltado, completado, hover y símbolos.
/// </remarks>
public sealed class FluentLanguageServer : ILanguageService, IFormattingService
{
    private readonly DocumentStore store;
    private readonly FasmFormatter formatter;
    private readonly IncidentRecorder? incidents;
    private readonly FdocCatalog docs;

    /// <summary>Indentación de reserva cuando no hay configuración legible.</summary>
    private const string DefaultIndentUnit = "    ";

    /// <summary>Crea el servidor sin registro estructurado.</summary>
    public FluentLanguageServer()
        : this((ILoggerFactory?)null)
    {
    }

    /// <summary>
    /// Crea el servidor con registro estructurado opcional. Los fallos internos
    /// del pipeline y los snapshots descartados se escriben con
    /// <see cref="ILoggerFactory"/>. La documentación se carga una sola vez al
    /// iniciar el servicio, resolviendo el idioma según el sistema operativo.
    /// </summary>
    /// <param name="loggerFactory">Fábrica de registro; puede ser <c>null</c>.</param>
    /// <param name="incidents">
    /// Registro de sucesos compartido con el IDE; puede ser <c>null</c>. Se usa
    /// para trazar los fallos inesperados del motor de formateo.
    /// </param>
    public FluentLanguageServer(ILoggerFactory? loggerFactory, IncidentRecorder? incidents = null)
        : this(new FdocCatalog(), loggerFactory, incidents)
    {
    }

    /// <summary>
    /// Crea el servidor con un índice de documentación explícito, útil para
    /// pruebas o para fijar un idioma y directorio de <c>.fdoc.json</c>.
    /// </summary>
    public FluentLanguageServer(
        FdocCatalog docs,
        ILoggerFactory? loggerFactory = null,
        IncidentRecorder? incidents = null)
    {
        this.docs = docs ?? throw new ArgumentNullException(nameof(docs));
        store = new DocumentStore(loggerFactory);
        this.incidents = incidents;
        formatter = new FasmFormatter(incidents: incidents);
    }

    /// <summary>Índice de documentación del lenguaje usado por este servicio.</summary>
    public FdocCatalog Documentation => docs;

    /// <summary>
    /// Ruta física del documento vigente, usada para resolver
    /// <c>.editorconfig</c> desde su directorio hacia arriba. El IDE la asigna
    /// al abrir un proyecto o archivo fuente. Si es <c>null</c>, se intenta
    /// derivar del URI.
    /// </summary>
    public string? DocumentFilePath { get; set; }

    /// <inheritdoc />
    public void OpenDocument(string uri, string text, int version = 1) => store.Open(uri, text, version);

    /// <inheritdoc />
    public void UpdateDocument(string uri, string text, int version = 1) => store.Update(uri, text, version);

    /// <inheritdoc />
    public void CloseDocument(string uri) => store.Close(uri);

    /// <inheritdoc />
    public void SetDocumentGroup(string documentUri, IReadOnlyList<string> sourceUris) =>
        store.SetDocumentGroup(documentUri, sourceUris);

    /// <inheritdoc />
    public void ClearDocumentGroup(string documentUri) => store.ClearDocumentGroup(documentUri);

    /// <inheritdoc />
    public string? GetDocumentText(string uri) => store.GetText(uri);

    /// <inheritdoc />
    /// <remarks>
    /// Una cancelación es cooperativa y rutinaria (el usuario sigue
    /// escribiendo): nunca se propaga al IDE, que la interpreta como «sin
    /// snapshot». El cálculo interno sí se interrumpe.
    /// </remarks>
    public DocumentSnapshot? GetSnapshot(string uri, CancellationToken cancellationToken = default)
    {
        try
        {
            return store.GetSnapshot(uri, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<LspDiagnostic> ValidateDocument(string uri, CancellationToken cancellationToken = default)
    {
        try
        {
            return store.GetDiagnostics(uri, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<LspDiagnostic>();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HighlightToken> GetHighlightTokens(string uri, CancellationToken cancellationToken = default)
    {
        try
        {
            return store.GetHighlightTokens(uri, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<HighlightToken>();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<TextEdit> FormatDocument(string uri)
    {
        try
        {
            DocumentSnapshot? snapshot = store.GetSnapshot(uri);
            return snapshot is null
                ? Array.Empty<TextEdit>()
                : formatter.FormatDocument(snapshot.Text, ResolveFormattingPath(uri));
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<TextEdit>();
        }
        catch (Exception ex)
        {
            incidents?.RecordException(ex, "FluentLanguageServer.FormatDocument", uri);
            return Array.Empty<TextEdit>();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<TextEdit> FormatRange(string uri, LspRange range)
    {
        try
        {
            DocumentSnapshot? snapshot = store.GetSnapshot(uri);
            return snapshot is null
                ? Array.Empty<TextEdit>()
                : formatter.FormatRange(snapshot.Text, ResolveFormattingPath(uri), range);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<TextEdit>();
        }
        catch (Exception ex)
        {
            incidents?.RecordException(ex, "FluentLanguageServer.FormatRange", uri);
            return Array.Empty<TextEdit>();
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<TextEdit> FormatOnType(string uri, Position position, char trigger)
    {
        try
        {
            DocumentSnapshot? snapshot = store.GetSnapshot(uri);
            return snapshot is null
                ? Array.Empty<TextEdit>()
                : formatter.FormatOnType(snapshot.Text, ResolveFormattingPath(uri), position, trigger);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<TextEdit>();
        }
        catch (Exception ex)
        {
            incidents?.RecordException(ex, "FluentLanguageServer.FormatOnType", uri);
            return Array.Empty<TextEdit>();
        }
    }

    /// <inheritdoc />
    public string GetIndentUnit(string uri)
    {
        try
        {
            return formatter.GetIndentUnit(ResolveFormattingPath(uri));
        }
        catch (OperationCanceledException)
        {
            return DefaultIndentUnit;
        }
        catch (Exception ex)
        {
            incidents?.RecordException(ex, "FluentLanguageServer.GetIndentUnit", uri);
            return DefaultIndentUnit;
        }
    }

    private string? ResolveFormattingPath(string uri)
    {
        // El URI identifica siempre el documento correcto; DocumentFilePath es
        // solo un respaldo para documentos sin archivo asociado.
        if (Uri.TryCreate(uri, UriKind.Absolute, out Uri? parsed) && parsed.IsFile)
        {
            return parsed.LocalPath;
        }

        if (!string.IsNullOrWhiteSpace(DocumentFilePath))
        {
            return DocumentFilePath;
        }

        return Path.IsPathRooted(uri) ? uri : null;
    }

    /// <inheritdoc />
    public LanguageCapabilities GetCapabilities() =>
        new([ '.', '@', '[', '<' ]);

    /// <inheritdoc />
    public CompletionList GetCompletions(string uri, Position position, CancellationToken cancellationToken = default)
    {
        try
        {
            var snapshot = store.GetSnapshot(uri, cancellationToken);
            if (snapshot is null)
            {
                return CreateEmptyCompletionList(position);
            }

            // Un documento vacío sigue siendo un contexto raíz válido: Ctrl+Espacio
            // debe ofrecer los constructores canónicos aun antes de escribir código.
            return LocalizeCompletions(
                ContextualCompletionProvider.GetCompletions(snapshot, position, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            // El usuario sigue escribiendo: la solicitud en vuelo ya no
            // interesa. El IDE descarta la lista por no llevar versión.
            return CreateEmptyCompletionList(position);
        }
    }

    private static CompletionList CreateEmptyCompletionList(Position position) =>
        new(
            IsIncomplete: false,
            Items: Array.Empty<LspCompletionItem>(),
            ReplaceRange: null,
            Context: "Raíz",
            Caret: position,
            Version: null);

    /// <summary>
    /// Aplica el catálogo externo a los ítems que tienen clave canónica. Los
    /// ítems sin entrada en <c>fdoc.json</c> conservan los metadatos de Core.
    /// </summary>
    private CompletionList LocalizeCompletions(CompletionList completions)
    {
        var items = new LspCompletionItem[completions.Items.Count];
        for (int index = 0; index < items.Length; index++)
        {
            LspCompletionItem item = completions.Items[index];
            string? key = FdocKeys.ForCompletionItem(item);
            items[index] = key is not null && docs.TryGet(key, out FdocEntry? entry)
                ? ApplyFdoc(item, key, entry)
                : item;
        }

        return completions with { Items = items };
    }

    private LspCompletionItem ApplyFdoc(LspCompletionItem item, string key, FdocEntry entry)
    {
        string? summary = string.IsNullOrWhiteSpace(entry.Summary) ? null : entry.Summary;
        return item with
        {
            Detail = summary ?? item.Detail,
            Documentation = MarkupContent.Markdown(docs.Format(key)),
            Fdoc = docs.GetCard(key),
            Metadata = item.Metadata is { } metadata
                ? metadata with { Description = summary ?? metadata.Description }
                : null,
        };
    }

    /// <inheritdoc />
    public Hover? GetHover(string uri, Position position)
    {
        var snapshot = store.GetSnapshot(uri);
        if (snapshot is null || string.IsNullOrEmpty(snapshot.Text))
        {
            return null;
        }

        int offset = snapshot.Lines.ToOffset(position);

        // Si el offset está dentro de un comentario o cadena, no mostrar hover.
        if (IsInsideCommentOrString(snapshot, offset))
        {
            return null;
        }

        var tokens = snapshot.LexResult.Tokens;
        int index = FindTokenIndex(tokens, offset);
        if (index < 0)
        {
            return null;
        }

        var token = tokens[index];

        // 0. Porción de registro: gprN:32, gprN:16, gprN:8, gprN:8..15, gprN:64
        var sliceHover = TryGetGprSliceHover(snapshot, tokens, index, offset, docs);
        if (sliceHover is not null)
        {
            return sliceHover;
        }

        // 0b. Tupla de efectos como receptor: (ipr; gpr1.decrement).flowLoop
        if (token.Kind == TokenKind.Identifier &&
            index >= 2 &&
            tokens[index - 1].Kind == TokenKind.Dot &&
            tokens[index - 2].Kind == TokenKind.CloseParen)
        {
            var hover = GetEffectTupleHover(snapshot, tokens, index - 2, token, offset, docs);
            if (hover != null)
            {
                return hover;
            }
        }

        // 0c. Puerto con nombre del catálogo: port.<nombre>
        if (token.Kind == TokenKind.Identifier &&
            index >= 2 &&
            tokens[index - 1].Kind == TokenKind.Dot &&
            tokens[index - 2].Kind == TokenKind.Port)
        {
            var portHover = GetNamedPortHover(snapshot, tokens[index - 2], token, offset, docs);
            if (portHover is not null)
            {
                return portHover;
            }
        }

        // 1. Member access: caret en el miembro (ej. copy en gpr1.copy)
        if (token.Kind == TokenKind.Identifier &&
            index >= 2 &&
            tokens[index - 1].Kind == TokenKind.Dot &&
            tokens[index - 2].Kind == TokenKind.Identifier)
        {
            var receiverToken = tokens[index - 2];
            var memberToken = token;
            return GetMemberHover(snapshot, receiverToken, memberToken, offset, docs);
        }

        // 1b. Member access: caret en el receptor (ej. gpr1 en gpr1.copy)
        // Buscar hacia adelante: receptor . miembro
        if (token.Kind == TokenKind.Identifier &&
            index + 2 < tokens.Count &&
            tokens[index + 1].Kind == TokenKind.Dot &&
            tokens[index + 2].Kind == TokenKind.Identifier)
        {
            var receiverToken = token;
            var memberToken = tokens[index + 2];
            // Verificar que el offset está dentro del receptor
            if (offset >= receiverToken.Span.Start && offset <= receiverToken.Span.End)
            {
                return GetMemberHover(snapshot, receiverToken, memberToken, offset, docs);
            }
        }

        // 2. Identifier o palabra contextual simple: gpr0, frf, ipr, Stack, cpu, port, bit, byte, etc.
        if (token.Kind == TokenKind.Identifier ||
            token.Kind == TokenKind.Magnitude ||
            token.Kind == TokenKind.Port ||
            token.Kind == TokenKind.DefaultValue ||
            token.Kind == TokenKind.If ||
            token.Kind == TokenKind.Not ||
            token.Kind == TokenKind.And ||
            token.Kind == TokenKind.Or ||
            token.Kind == TokenKind.Equal ||
            token.Kind == TokenKind.Unequal)
        {
            return GetIdentifierHover(snapshot, token, offset, docs);
        }

        // 3. Label @etiqueta
        if (token.Kind == TokenKind.Label)
        {
            return GetLabelHover(snapshot, token, offset);
        }

        return null;
    }

    private static bool IsInsideCommentOrString(DocumentSnapshot snapshot, int offset)
    {
        foreach (var comment in snapshot.LexResult.Comments)
        {
            // Comentarios de línea: incluir el final en la zona "no código"
            bool atLineCommentEnd = !comment.IsBlock && offset == comment.Span.End;
            if (offset >= comment.Span.Start && (offset < comment.Span.End || atLineCommentEnd))
            {
                return true;
            }
        }

        foreach (var token in snapshot.LexResult.Tokens)
        {
            if (token.Kind == TokenKind.String &&
                offset >= token.Span.Start &&
                offset <= token.Span.End)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Quick Info de un verbo recibido sobre la tupla de efectos
    /// <c>(ipr; gpr1.decrement)</c>: hoy solo <c>flowLoop</c> es verbo de par en
    /// el catálogo. El hover explica el contrato completo (contador gpr1 de 64
    /// bits, carga previa FASM5006 y recarga tras flowCall FASM5003) porque el
    /// receptor no es un identificador simple y el hover genérico de verbo no
    /// llega a él.
    /// </summary>
    private static Hover? GetEffectTupleHover(
        DocumentSnapshot snapshot,
        IReadOnlyList<Token> tokens,
        int closerIndex,
        Token memberToken,
        int offset,
        FdocCatalog docs)
    {
        if (memberToken.Text.Equals("test", StringComparison.Ordinal)
            && IsTestEffectTuple(tokens, closerIndex)
            && LspCatalog.TryGetItem("test", out LspCompletionItem testItem)
            && string.Equals(testItem.Metadata?.Category, "Verbos", StringComparison.Ordinal))
        {
            int testOpener = FindMatchingOpenParen(tokens, closerIndex);
            if (testOpener >= 0)
            {
                var testRange = new LspRange(
                    snapshot.Lines.ToPosition(tokens[testOpener].Span.Start),
                    snapshot.Lines.ToPosition(memberToken.Span.End));
                return new Hover(CreateHover(testItem, docs).Contents, testRange);
            }
        }

        if (memberToken.Text.Equals("compare", StringComparison.Ordinal)
            && IsCompareEffectTuple(tokens, closerIndex)
            && LspCatalog.TryGetItem("compare", out LspCompletionItem compareItem)
            && string.Equals(compareItem.Metadata?.Category, "Verbos", StringComparison.Ordinal))
        {
            int compareOpener = FindMatchingOpenParen(tokens, closerIndex);
            if (compareOpener >= 0)
            {
                var compareRange = new LspRange(
                    snapshot.Lines.ToPosition(tokens[compareOpener].Span.Start),
                    snapshot.Lines.ToPosition(memberToken.Span.End));
                return new Hover(CreateHover(compareItem, docs).Contents, compareRange);
            }
        }

        if (memberToken.Text.Equals("add", StringComparison.Ordinal)
            && IsAddEffectTuple(tokens, closerIndex)
            && LspCatalog.TryGetItem("add", out LspCompletionItem addItem)
            && string.Equals(addItem.Metadata?.Category, "Verbos", StringComparison.Ordinal))
        {
            int addOpener = FindMatchingOpenParen(tokens, closerIndex);
            if (addOpener >= 0)
            {
                var addRange = new LspRange(
                    snapshot.Lines.ToPosition(tokens[addOpener].Span.Start),
                    snapshot.Lines.ToPosition(memberToken.Span.End));
                return new Hover(CreateHover(addItem, docs).Contents, addRange);
            }
        }

        if (!TryParseEffectTuple(tokens, closerIndex, out string high, out string low))
        {
            return null;
        }

        if (high != "ipr" || low != "gpr1.decrement" ||
            !memberToken.Text.Equals("flowLoop", StringComparison.Ordinal))
        {
            return null;
        }

        int openerIndex = FindMatchingOpenParen(tokens, closerIndex);
        if (openerIndex < 0)
        {
            return null;
        }

        var range = new LspRange(
            snapshot.Lines.ToPosition(tokens[openerIndex].Span.Start),
            snapshot.Lines.ToPosition(memberToken.Span.End));

        Hover? flowLoopFdoc = TryCreateFdocHover(docs, FdocKeys.ForVerb("flowLoop"), range);
        if (flowLoopFdoc is not null)
        {
            return flowLoopFdoc;
        }

        string markdown =
            "**(ipr; gpr1.decrement).flowLoop(@etiqueta)**\n\n---\n" +
            "- **Categoría:** Verbos (flujo)\n" +
            "- **Instrucción:** LOOP (`48 E2 rel8`)\n" +
            "- **Descripción:** Decrementa el contador completo gpr1 (64 bits, REX.W) y salta a @etiqueta mientras no sea cero; no modifica frf.\n" +
            "- **Contador:** gpr1 completo — debe cargarse antes del bucle (FASM5006) y recargarse si ipr.flowCall(...) lo invalidó (FASM5003).\n" +
            "- **Forma antigua:** ipr.flowLoop(@etiqueta) se rechaza con FASM4001; la tupla de efectos es obligatoria.";

        return new Hover(MarkupContent.Markdown(markdown), range);
    }

    private static bool IsTestEffectTuple(IReadOnlyList<Token> tokens, int closerIndex)
    {
        int opener = FindMatchingOpenParen(tokens, closerIndex);
        if (opener < 0)
        {
            return false;
        }

        string normalized = string.Concat(tokens
            .Skip(opener)
            .Take(closerIndex - opener + 1)
            .Select(token => token.Text));
        return normalized == "(frf.zero;frf.parity;frf.carry(0);frf.overflow(0))";
    }

    /// <summary>
    /// Reconoce la tupla canónica de <c>compare</c>
    /// <c>(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)</c>
    /// terminada en <c>closerIndex</c>.
    /// </summary>
    private static bool IsCompareEffectTuple(IReadOnlyList<Token> tokens, int closerIndex)
    {
        int opener = FindMatchingOpenParen(tokens, closerIndex);
        if (opener < 0)
        {
            return false;
        }

        string normalized = string.Concat(tokens
            .Skip(opener)
            .Take(closerIndex - opener + 1)
            .Select(token => token.Text));
        return normalized == "(frf.zero;frf.carry;frf.overflow;frf.parity;frf.adjust)";
    }

    /// <summary>
    /// Reconoce la tupla canónica de <c>add</c>
    /// <c>(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)</c>
    /// terminada en <c>closerIndex</c>.
    /// </summary>
    private static bool IsAddEffectTuple(IReadOnlyList<Token> tokens, int closerIndex)
    {
        int opener = FindMatchingOpenParen(tokens, closerIndex);
        if (opener < 0)
        {
            return false;
        }

        string normalized = string.Concat(tokens
            .Skip(opener)
            .Take(closerIndex - opener + 1)
            .Select(token => token.Text));
        const string flags = ";frf.zero;frf.carry;frf.overflow;frf.parity;frf.adjust)";
        return normalized.StartsWith("(gpr", StringComparison.Ordinal)
            && normalized.EndsWith(flags, StringComparison.Ordinal);
    }

    /// <summary>
    /// Quick Info de un puerto con nombre del catálogo (<c>port.com1</c>):
    /// dirección hexadecimal, ancho físico, modo de uso (directo en
    /// <c>address</c> o solo vía <c>gpr2.copy(...)</c> + <c>gpr2:16</c>) y
    /// descripción hardware (proposal-0038).
    /// </summary>
    private static Hover? GetNamedPortHover(
        DocumentSnapshot snapshot,
        Token portToken,
        Token nameToken,
        int offset,
        FdocCatalog docs)
    {
        if (offset < nameToken.Span.Start || offset > nameToken.Span.End)
        {
            return null;
        }

        if (!PortCatalog.TryGetEntry(nameToken.Text, out PortEntry entry))
        {
            return null;
        }

        var range = new LspRange(
            snapshot.Lines.ToPosition(portToken.Span.Start),
            snapshot.Lines.ToPosition(nameToken.Span.End));

        Hover? portFdoc = TryCreateFdocHover(docs, FdocKeys.ForPort(entry.QualifiedName), range);
        if (portFdoc is not null)
        {
            return portFdoc;
        }

        string usage = entry.SupportsDirectAddress
            ? "Admite 'address' directo en port.outputIO/port.inputIO (inmediato imm8); su dirección también se carga en un gpr con copy."
            : $"Su dirección ({entry.AddressHex}) no cabe en el inmediato imm8: cárguela con 'gpr2.copy({entry.QualifiedName})' y use 'address gpr2:16'.";

        string markdown =
            $"**{entry.QualifiedName}**\n\n---\n" +
            "- **Categoría:** Puertos (E/S)\n" +
            $"- **Dirección:** `{entry.AddressHex}`\n" +
            $"- **Ancho físico:** `{entry.WidthDisplay}`\n" +
            $"- **Uso:** {usage}\n" +
            $"- **Hardware:** {entry.Description}";

        return new Hover(MarkupContent.Markdown(markdown), range);
    }

    /// <summary>
    /// Interpreta <c>(alto; bajo[.miembro])</c> terminado en <c>closerIndex</c>
    /// y devuelve sus dos elementos canónicos.
    /// </summary>
    private static bool TryParseEffectTuple(
        IReadOnlyList<Token> tokens,
        int closerIndex,
        out string high,
        out string low)
    {
        high = string.Empty;
        low = string.Empty;

        int openerIndex = FindMatchingOpenParen(tokens, closerIndex);
        if (openerIndex < 0)
        {
            return false;
        }

        int depth = 0;
        int semicolon = -1;
        for (int index = openerIndex + 1; index < closerIndex; index++)
        {
            Token token = tokens[index];
            if (token.Kind == TokenKind.OpenParen)
            {
                depth++;
            }
            else if (token.Kind == TokenKind.CloseParen)
            {
                depth--;
            }
            else if (token.Kind == TokenKind.Semicolon && depth == 0)
            {
                semicolon = index;
                break;
            }
        }

        if (semicolon <= openerIndex || semicolon + 1 >= closerIndex ||
            tokens[semicolon - 1].Kind != TokenKind.Identifier ||
            tokens[semicolon + 1].Kind != TokenKind.Identifier)
        {
            return false;
        }

        high = tokens[semicolon - 1].Text;
        low = tokens[semicolon + 1].Text;
        if (semicolon + 3 < closerIndex &&
            tokens[semicolon + 2].Kind == TokenKind.Dot &&
            tokens[semicolon + 3].Kind == TokenKind.Identifier)
        {
            low += "." + tokens[semicolon + 3].Text;
        }

        return true;
    }

    private static int FindMatchingOpenParen(IReadOnlyList<Token> tokens, int closerIndex)
    {
        int depth = 0;
        for (int index = closerIndex; index >= 0; index--)
        {
            Token token = tokens[index];
            if (token.Kind == TokenKind.CloseParen)
            {
                depth++;
            }
            else if (token.Kind == TokenKind.OpenParen)
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        return -1;
    }

    private static Hover? GetMemberHover(
        DocumentSnapshot snapshot,
        Token receiverToken,
        Token memberToken,
        int offset,
        FdocCatalog docs)
    {
        string receiver = receiverToken.Text;
        string member = memberToken.Text;

        // Calcular rango exacto: desde el inicio del receptor hasta el final del miembro
        int rangeStart = receiverToken.Span.Start;
        int rangeEnd = memberToken.Span.End;
        var range = new LspRange(
            snapshot.Lines.ToPosition(rangeStart),
            snapshot.Lines.ToPosition(rangeEnd));

        // Documentación externa por clave canónica antes de los respaldos de Core.
        string? fdocKey = receiver switch
        {
            "frf" => FdocKeys.ForFlag(member),
            "ipr" => FdocKeys.ForUnit("ipr"),
            "port" => FdocKeys.ForPort(member),
            _ => null,
        };
        if (fdocKey is not null)
        {
            Hover? memberFdoc = TryCreateFdocHover(docs, fdocKey, range);
            if (memberFdoc is not null)
            {
                return memberFdoc;
            }
        }

        // Resolver receptor físico
        if (RegisterModel.TryResolveName(receiverToken, out var receiverRef))
        {
            // gprN
            if (receiverRef.Unit == RegisterUnit.Gpr)
            {
                // Primero verbos válidos para el registro
                var verbHover = GetVerbForReceiverHover("gpr", receiverRef.Index, member, range, docs);
                if (verbHover != null)
                {
                    return verbHover;
                }
            }

            // Frf
            if (receiverRef.Unit == RegisterUnit.Frf)
            {
                // Primero intentar como bandera/miembro de Frf
                var flagHover = GetFlagMemberHover(member, range, docs);
                if (flagHover != null)
                {
                    return flagHover;
                }

                // Luego intentar como verbo de frf
                var verbHover = GetVerbForReceiverHover("frf", -1, member, range, docs);
                if (verbHover != null)
                {
                    return verbHover;
                }
            }

            // ipr
            if (receiverRef.Unit == RegisterUnit.Ipr)
            {
                // Miembros directos de ipr
                var iprHover = GetIprMemberHover(member, range, docs);
                if (iprHover != null)
                {
                    return iprHover;
                }

                // Verbos de ipr
                var verbHover = GetVerbForReceiverHover("ipr", -1, member, range, docs);
                if (verbHover != null)
                {
                    return verbHover;
                }
            }

            // Stack
            if (receiverRef.Unit == RegisterUnit.Stack)
            {
                var stackHover = GetStackMemberHover(member, range, docs);
                if (stackHover != null)
                {
                    return stackHover;
                }

                var verbHover = GetVerbForReceiverHover("Stack", -1, member, range, docs);
                if (verbHover != null)
                {
                    return verbHover;
                }
            }

            // cpu
            if (receiverRef.Unit == RegisterUnit.Cpu)
            {
                var cpuHover = GetCpuMemberHover(member, range, docs);
                if (cpuHover != null)
                {
                    return cpuHover;
                }

                var verbHover = GetVerbForReceiverHover("cpu", -1, member, range, docs);
                if (verbHover != null)
                {
                    return verbHover;
                }
            }
        }

        // Miembros de directivas de sección y de contrato (dt.define,
        // ex.routines, rt.define, d.id, d.value, d.returns, d.run, c.target,
        // c.inputs, c.output): Quick Info con firma única según el contexto.
        var directiveHover = GetDirectiveMemberHover(receiver, member, range, docs);
        if (directiveHover != null)
        {
            return directiveHover;
        }

        // Receptor es un símbolo de datos [numA] -> miembros: capacidad, etc.
        if (snapshot.SemanticResult is { } semantic)
        {
            if (semantic.Symbols.TryGetData(receiver, out var data))
            {
                return GetDataSymbolMemberHover(data, member, range);
            }

            // Receptor es un parámetro de rutina (alias arg1..arg4) -> mostrar registro físico
            foreach (var routine in semantic.Symbols.Routines)
            {
                var param = routine.Parameters.FirstOrDefault(p => p.Name == receiver);
                if (param != null)
                {
                    return GetParameterHover(param, member, range);
                }
            }
        }

        // Fallback: buscar en catálogo como "Receiver.Member"
        string fullName = receiver + "." + member;
        if (LspCatalog.TryGetItem(fullName, out var item))
        {
            var hover = CreateHover(item, docs);
            return hover with { Range = range };
        }

        // DEBUG: Si llegamos aquí, no se resolvió
        System.Diagnostics.Debug.WriteLine($"GetMemberHover: no resuelto para {receiver}.{member}");
        return null;
    }

    private static Hover? TryGetGprSliceHover(
        DocumentSnapshot snapshot,
        IReadOnlyList<Token> tokens,
        int index,
        int offset,
        FdocCatalog docs)
    {
        // Buscar el patrón gprN : Integer [.. Integer] alrededor del token bajo el cursor.
        for (int start = Math.Max(0, index - 4); start <= index; start++)
        {
            if (start + 2 >= tokens.Count ||
                tokens[start].Kind != TokenKind.Identifier ||
                !RegisterModel.TryGetGprIndex(tokens[start].Text, out int gprIndex) ||
                gprIndex < 0 ||
                gprIndex >= LanguageCatalog.Gprs.Count ||
                tokens[start + 1].Kind != TokenKind.Colon ||
                tokens[start + 2].Kind != TokenKind.Integer)
            {
                continue;
            }

            int last = start + 2;
            string? endText = null;
            if (last + 2 < tokens.Count &&
                tokens[last + 1].Kind == TokenKind.DotDot &&
                tokens[last + 2].Kind == TokenKind.Integer)
            {
                last += 2;
                endText = tokens[last].Text;
            }

            if (offset < tokens[start].Span.Start || offset > tokens[last].Span.End)
            {
                continue;
            }

            if (!RegisterModel.TryParseView(tokens[start + 2].Text, endText, out RegisterView view))
            {
                return null;
            }

            GprDescriptor gpr = LanguageCatalog.Gprs[gprIndex];
            string canonicalSuffix = view switch
            {
                RegisterView.Full => string.Empty,
                RegisterView.Low32 => ":32",
                RegisterView.Low16 => ":16",
                RegisterView.Low8 => ":8",
                RegisterView.High8 => ":8..15",
                _ => string.Empty,
            };
            RegisterViewDescriptor? descriptor = gpr.ValidViews.FirstOrDefault(
                candidate => candidate.Suffix == canonicalSuffix);
            if (descriptor is null)
            {
                // La porción existe en otro GPR pero no en este (por ejemplo
                // gpr4:8..15): el diagnóstico lo explica y el hover no debe
                // presentarla como válida.
                return null;
            }

            string label = view == RegisterView.Full
                ? tokens[start].Text
                : tokens[start].Text + ":" + tokens[start + 2].Text +
                    (endText is null ? "" : ".." + endText);
            string effect = descriptor.Effect;
            int bits = view switch
            {
                RegisterView.Low32 => 32,
                RegisterView.Low16 => 16,
                RegisterView.Low8 or RegisterView.High8 => 8,
                _ => 64,
            };

            var range = new LspRange(
                snapshot.Lines.ToPosition(tokens[start].Span.Start),
                snapshot.Lines.ToPosition(tokens[last].Span.End));

            Hover? registerFdoc = TryCreateFdocHover(docs, FdocKeys.ForRegister(gpr.Name), range);
            if (registerFdoc is not null)
            {
                return registerFdoc;
            }

            string markdown = $"**{label}**\n\n---\n- **Categoría:** Registros\n- **Descripción:** {effect}\n- **Ancho:** {bits} bits\n- **Registro físico:** {GetGprHardwareRef(gprIndex)}";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        return null;
    }

    private static Hover? GetFlagMemberHover(string member, LspRange range, FdocCatalog docs)
    {
        Hover? flagFdoc = TryCreateFdocHover(docs, FdocKeys.ForFlag(member), range);
        if (flagFdoc is not null)
        {
            return flagFdoc;
        }

        // Bandera física
        if (FlagCatalog.TryGetFlags(member, out var flags) && flags != FlagSet.None)
        {
            string desc = FlagCatalog.Describe(flags);
            string markdown = $"**frf.{member}**\n\n---\n- **Categoría:** Banderas (frf)\n- **Significado:** {GetPhysicalMeaning(member)}\n- **Bits evaluados:** {desc}\n- **Actualizada por:** {GetWhoUpdates(member)}";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        // Alias legible
        if (FlagCatalog.Aliases.TryGetValue(member, out var aliasFlags))
        {
            var canonical = FlagCatalog.Aliases
                .Where(kvp => kvp.Value == aliasFlags && kvp.Key != member)
                .Select(kvp => $"frf.{kvp.Key}")
                .FirstOrDefault();

            string desc = FlagCatalog.Describe(aliasFlags);
            string markdown = $"**frf.{member}** (alias legible)\n\n---\n- **Categoría:** Banderas (frf)\n- **Forma canónica:** {canonical ?? "frf." + member}\n- **Bits evaluados:** {desc}";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        return null;
    }

    private static Hover? GetIprMemberHover(string member, LspRange range, FdocCatalog docs)
    {
        Hover? iprFdoc = TryCreateFdocHover(docs, FdocKeys.ForUnit("ipr"), range);
        if (iprFdoc is not null)
        {
            return iprFdoc;
        }

        if (member.Equals("current", StringComparison.Ordinal))
        {
            string markdown = $"**ipr.current**\n\n---\n- **Categoría:** Registros\n- **Descripción:** Puntero de instrucción actual (RIP).\n- **Uso:** Solo lectura en contextos de dirección relativa.";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        return null;
    }

    private static Hover? GetStackMemberHover(string member, LspRange range, FdocCatalog docs)
    {
        if (member is "push" or "pop" or "reserve" or "release")
        {
            Hover? stackFdoc = TryCreateFdocHover(docs, FdocKeys.ForVerb(member), range);
            if (stackFdoc is not null)
            {
                return stackFdoc;
            }
        }

        var members = new Dictionary<string, string>
        {
            ["push"] = "Apila un operando en la pila (PUSH). Receptor: Stack. Argumento: registro | memoria | port.",
            ["pop"] = "Desapila hacia un registro o frf (POP). Receptor: registro | frf. Argumento: Stack.",
            ["reserve"] = "Reserva espacio en la pila (SUB RSP). Receptor: Stack. Argumento: byte:N.",
            ["release"] = "Libera espacio en la pila (ADD RSP). Receptor: Stack. Argumento: byte:N.",
        };

        if (members.TryGetValue(member, out var desc))
        {
            string markdown = $"**Stack.{member}**\n\n---\n- **Categoría:** Pila\n- **Descripción:** {desc}";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        return null;
    }

    private static Hover? GetCpuMemberHover(string member, LspRange range, FdocCatalog docs)
    {
        if (member is "noOperation" or "pause" or "halt")
        {
            Hover? cpuFdoc = TryCreateFdocHover(docs, FdocKeys.ForVerb(member), range);
            if (cpuFdoc is not null)
            {
                return cpuFdoc;
            }
        }

        var members = new Dictionary<string, string>
        {
            ["noOperation"] = "Operación nula (NOP). No modifica estado.",
            ["pause"] = "Pausa eficiente para spin-locks (PAUSE / F3 90).",
            ["halt"] = "Detención de la CPU hasta interrupción (HLT).",
        };

        if (members.TryGetValue(member, out var desc))
        {
            string markdown = $"**cpu.{member}**\n\n---\n- **Categoría:** Control de máquina\n- **Descripción:** {desc}";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        return null;
    }

    private static Hover? GetVerbForReceiverHover(
        string receiverType,
        int receiverIndex,
        string member,
        LspRange range,
        FdocCatalog docs)
    {
        // Buscar el verbo en el catálogo de verbos
        if (!VerbCatalog.Definitions.TryGetValue(member, out var verbDef))
        {
            return null;
        }

        // Verificar si el verbo acepta este tipo de receptor
        var receiverShape = receiverType switch
        {
            "gpr" => ReceiverShape.Register,
            "frf" => ReceiverShape.Frf,
            "ipr" => ReceiverShape.Ipr,
            "Stack" => ReceiverShape.Stack,
            "cpu" => ReceiverShape.Cpu,
            _ => ReceiverShape.None
        };

        if ((verbDef.Receivers & receiverShape) == 0)
        {
            return null;
        }

        // Documentación externa por clave canónica (preferente sobre los respaldos de Core).
        Hover? verbFdoc = TryCreateFdocHover(docs, FdocKeys.ForVerb(member), range);
        if (verbFdoc is not null)
        {
            return verbFdoc;
        }

        // Buscar descriptor enriquecido en LanguageCatalog
        var verbDesc = LanguageCatalog.Verbs.FirstOrDefault(v => v.Name == member);

        if (verbDesc == default)
        {
            // Fallback sin metadatos enriquecidos
            string markdown = $"**{receiverType}.{member}**\n\n---\n- **Categoría:** Verbos\n- **Receptor:** {receiverType}\n- **Descripción:** {verbDef.MinArguments}..{verbDef.MaxArguments} argumentos";
            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        string verbMarkdown = $"**{receiverType}.{verbDesc.Name}**\n\n---\n- **Categoría:** Verbos\n- **Descripción:** {verbDesc.Description}\n- **Receptores válidos:** {string.Join(", ", verbDesc.Receivers)}\n- **Argumentos:** {verbDef.MinArguments}..{verbDef.MaxArguments}\n- **Banderas afectadas:** {verbDesc.FlagsAffected}";

        return new Hover(MarkupContent.Markdown(verbMarkdown), range);
    }

    /// <summary>Receptores de directivas fluidas cuyos miembros tienen Quick Info propio.</summary>
    private static readonly HashSet<string> DirectiveReceivers = new(StringComparer.Ordinal)
    {
        "dt", "ex", "rt", "d", "c",
    };

    /// <summary>
    /// Quick Info de los miembros de las directivas fluidas. <c>define</c> muestra
    /// una única firma según el contexto (<c>dt.</c> declara datos; <c>rt.</c>
    /// declara rutinas) y la documentación explica la Unidad/Tamaño sin repetir
    /// la descripción ni usar Markdown (la tarjeta lo pinta como texto plano).
    /// </summary>
    private static Hover? GetDirectiveMemberHover(string receiver, string member, LspRange range, FdocCatalog docs)
    {
        if (!DirectiveReceivers.Contains(receiver))
        {
            return null;
        }

        string? markdown = (receiver, member) switch
        {
            ("dt", "define") =>
                "**dt.define<byte:N>(d -> d.id(nombre).value(valor))**\n\n---\n"
                + "- **Categoría:** Directivas\n"
                + "- **Descripción:** Declara un símbolo de datos en .data.\n"
                + "- **Unidad/Tamaño:** La capacidad byte:N reserva N bytes para el símbolo y admite múltiplos binarios (kiloByte…); el valor se declara con d.value(...) y se lee con símbolo.value, su capacidad con símbolo.value.length y su dirección con símbolo.address.",
            ("rt", "define") =>
                "**rt.define(d -> { d.id(nombre).returns(gpr0).run(() -> { ... }) })**\n\n---\n"
                + "- **Categoría:** Directivas\n"
                + "- **Descripción:** Declara una rutina ejecutable.\n"
                + "- **Unidad/Tamaño:** d.run recibe los parámetros de entrada tipados (arg1<byte:N>… en gpr1, gpr2, gpr8 y gpr9) y la rutina puede declarar su registro de retorno con d.returns(gprN).",
            ("ex", "routines") =>
                "**ex.routines(rt -> { ... })**\n\n---\n"
                + "- **Categoría:** Directivas\n"
                + "- **Descripción:** Agrupa las definiciones de rutina de la sección .execute.",
            _ => null,
        };

        if (markdown != null)
        {
            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        // id, value, returns, run, target, inputs, output: ítem del catálogo.
        if (LspCatalog.TryGetItem(member, out var item))
        {
            var hover = CreateHover(item, docs);
            return hover with { Range = range };
        }

        return null;
    }

    private static Hover? GetDataSymbolMemberHover(DataSymbol data, string member, LspRange range)
    {
        // En .data, el símbolo solo tiene capacidad. No hay "miembros" reales,
        // pero si el usuario escribe [numA]. algo, podríamos informar.
        if (member.Equals("capacity", StringComparison.OrdinalIgnoreCase) ||
            member.Equals("size", StringComparison.OrdinalIgnoreCase))
        {
            string markdown = $"**{data.Name}.capacity**\n\n---\n- **Categoría:** Datos\n- **Símbolo:** {data.Name}\n- **Capacidad:** {data.ByteSize} bytes ({data.BitSize} bits)";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        return null;
    }

    private static Hover? GetParameterHover(RoutineParameter param, string member, LspRange range)
    {
        // Parámetros de rutina: alias -> registro físico asignado
        if (member.Equals("register", StringComparison.OrdinalIgnoreCase) ||
            member.Equals("reg", StringComparison.OrdinalIgnoreCase))
        {
            string gprName = $"gpr{param.RegisterIndex}";
            string markdown = $"**{param.Name}.register**\n\n---\n- **Categoría:** Parámetros\n- **Alias:** {param.Name}\n- **Registro físico:** {gprName} ({GetGprHardwareRef(param.RegisterIndex)})\n- **Magnitud:** {param.Magnitude.Display}";

            return new Hover(MarkupContent.Markdown(markdown), range);
        }

        return null;
    }

    private static Hover? GetIdentifierHover(DocumentSnapshot snapshot, Token token, int offset, FdocCatalog docs)
    {
        string name = token.Text;
        int rangeStart = token.Span.Start;
        int rangeEnd = token.Span.End;
        var range = new LspRange(
            snapshot.Lines.ToPosition(rangeStart),
            snapshot.Lines.ToPosition(rangeEnd));

        // 1. Catálogo LSP (registros, unidades, verbos, magnitudes, etc.)
        if (LspCatalog.TryGetItem(name, out var item))
        {
            var hover = CreateHover(item, docs);
            return hover with { Range = range };
        }

        // 2. Símbolos de datos .data
        if (snapshot.SemanticResult is { } semantic)
        {
            if (semantic.Symbols.TryGetData(name, out var data))
            {
                string markdown = $"**{data.Name}**\n\n---\n- **Categoría:** Datos\n- **Capacidad:** {data.Capacity.Display} ({data.ByteSize} bytes, {data.BitSize} bits)\n- **Declaración:** .data -> dt.define<{data.Capacity.Display}>(d -> d.id({data.Name})...)";

                return new Hover(MarkupContent.Markdown(markdown), range);
            }

            // 3. Rutinas
            if (semantic.Symbols.TryGetRoutine(name, out var routine))
            {
                var paramList = routine.Parameters.Count > 0
                    ? string.Join(", ", routine.Parameters.Select(p => $"{p.Name}:{p.Magnitude.Display}"))
                    : "Ninguno";

                string returnsInfo = routine.Returns is { } ret
                    ? ret.Display
                    : "Sin retorno (procedimiento)";

                string markdown = $"**{routine.DisplayName}**\n\n---\n- **Categoría:** Rutina\n- **Parámetros:** {paramList}\n- **Retorno:** {returnsInfo}\n- **Forma:** {(routine.IsImplicit ? "Implícita (_ -> ...)" : "Explícita")}";

                return new Hover(MarkupContent.Markdown(markdown), range);
            }

            // 4. Etiquetas locales
            foreach (var scope in semantic.Symbols.Routines)
            {
                if (semantic.Symbols.LabelsOf(scope).TryGetValue(name, out var label))
                {
                    string markdown = $"**{label.Name}**\n\n---\n- **Categoría:** Etiqueta local\n- **Rutina:** {scope.DisplayName}\n- **Uso:** Destino de salto (ipr.flowJump({label.Name}))";

                    return new Hover(MarkupContent.Markdown(markdown), range);
                }
            }

            // 5. Parámetros de la rutina actual (aliases arg1..arg4)
            var currentScope = FindRoutineScopeForOffset(semantic, offset);
            if (currentScope != null)
            {
                var param = currentScope.Parameters.FirstOrDefault(p => p.Name == name);
                if (param != null)
                {
                    string gprName = $"gpr{param.RegisterIndex}";
                    string markdown = $"**{param.Name}** (parámetro de entrada)\n\n---\n- **Categoría:** Parámetros\n- **Alias:** {param.Name}\n- **Registro físico asignado:** {gprName} ({GetGprHardwareRef(param.RegisterIndex)})\n- **Magnitud:** {param.Magnitude.Display}";

                    return new Hover(MarkupContent.Markdown(markdown), range);
                }
            }
        }

        return null;
    }

    private static Hover? GetLabelHover(DocumentSnapshot snapshot, Token token, int offset)
    {
        // Token.Label ya incluye el '@' en su Text (ej. "@bucle")
        string name = token.Text;
        int rangeStart = token.Span.Start;
        int rangeEnd = token.Span.End;
        var range = new LspRange(
            snapshot.Lines.ToPosition(rangeStart),
            snapshot.Lines.ToPosition(rangeEnd));

        if (snapshot.SemanticResult is { } semantic)
        {
            foreach (var scope in semantic.Symbols.Routines)
            {
                if (semantic.Symbols.LabelsOf(scope).TryGetValue(name, out var label))
                {
                    string md = $"**{label.Name}**\n\n---\n- **Categoría:** Etiqueta local\n- **Rutina:** {scope.DisplayName}\n- **Uso:** Destino de salto (Ipr.flowJump({label.Name}))";

                    return new Hover(MarkupContent.Markdown(md), range);
                }
            }
        }

        // Fallback: etiqueta no resuelta semánticamente
        string mdFallback = $"**{name}**\n\n---\n- **Categoría:** Etiqueta local\n- **Estado:** No resuelta en la tabla de símbolos actual";

        return new Hover(MarkupContent.Markdown(mdFallback), range);
    }

    private static RoutineSymbol? FindRoutineScopeForOffset(SemanticResult semantic, int offset)
    {
        foreach (var routine in semantic.Symbols.Routines)
        {
            if (routine.Definition.Span.Start <= offset && offset < routine.Definition.Span.End)
            {
                return routine;
            }
        }
        return null;
    }

    private static string GetGprHardwareRef(int index) => index switch
    {
        0 => "RAX", 1 => "RCX", 2 => "RDX", 3 => "RBX", 4 => "RSP", 5 => "RBP",
        6 => "RSI", 7 => "RDI", 8 => "R8", 9 => "R9", 10 => "R10", 11 => "R11",
        12 => "R12", 13 => "R13", 14 => "R14", 15 => "R15", _ => "?"
    };

    private static string GetPhysicalMeaning(string name) => name switch
    {
        "carry" => "Acarreo / préstamo sin signo (CF)",
        "parity" => "Paridad par del byte bajo (PF)",
        "adjust" => "Acarreo auxiliar BCD (AF)",
        "zero" => "Resultado igual a cero (ZF)",
        "interrupt" => "Habilitación de interrupciones (IF)",
        "direction" => "Dirección de bloques (DF: 0=adelante, 1=atrás)",
        "overflow" => "Desbordamiento con signo (OF)",
        _ => ""
    };

    private static string GetWhoUpdates(string name) => name switch
    {
        "carry" => "add, sub, compare, shift*, rotate*, *bit, frf.carry(...)",
        "parity" => "Operaciones ALU estándar",
        "adjust" => "add, sub, compare",
        "zero" => "Casi toda la ALU, compare, test",
        "interrupt" => "frf.interrupt(1 | 0)",
        "direction" => "frf.direction(1 | 0)",
        "overflow" => "add, sub, compare, multiply*",
        _ => ""
    };

    /// <inheritdoc />
    public IReadOnlyList<DocumentSymbol> GetDocumentSymbols(string uri)
    {
        var snapshot = store.GetSnapshot(uri);
        if (snapshot is null || string.IsNullOrEmpty(snapshot.Text))
        {
            return Array.Empty<DocumentSymbol>();
        }

        var dataSymbols = new List<DocumentSymbol>();
        var routineSymbols = new List<DocumentSymbol>();
        var dataNames = new HashSet<string>(StringComparer.Ordinal);
        var routineNames = new HashSet<string>(StringComparer.Ordinal);

        if (snapshot.SemanticResult is { } semantic)
        {
            foreach (var data in semantic.Symbols.DataSymbols)
            {
                if (!dataNames.Add(data.Name))
                {
                    continue;
                }

                dataSymbols.Add(new DocumentSymbol(
                    Name: data.Name,
                    Kind: SymbolKind.Field,
                    Range: ToRange(snapshot.Lines, data.Declaration.Span),
                    SelectionRange: ToRange(snapshot.Lines, data.Declaration.Span),
                    Detail: $"Datos · {data.ByteSize} bytes"));
            }

            foreach (var routine in semantic.Symbols.Routines)
            {
                string name = routine.Name ?? "<implícita>";
                if (!routineNames.Add(name))
                {
                    continue;
                }

                var children = new List<DocumentSymbol>();
                foreach (var label in semantic.Symbols.LabelsOf(routine).Values)
                {
                    children.Add(CreateLabelSymbol(snapshot, label.Name, label.Declaration.Span));
                }

                routineSymbols.Add(CreateRoutineSymbol(
                    snapshot,
                    name,
                    routine.Definition.Span,
                    routine.Definition.Name?.Span ?? routine.Definition.Span,
                    routine.Parameters.Count,
                    children));
            }
        }

        // Respaldo tolerante: completa huecos con el árbol parcial cuando la fase
        // semántica no pudo ligar todos los símbolos.
        if (snapshot.ParseResult.Root.Data is { } dataSection)
        {
            foreach (var definition in dataSection.Definitions)
            {
                if (definition.Name is not { } nameToken || !dataNames.Add(nameToken.Text))
                {
                    continue;
                }

                dataSymbols.Add(new DocumentSymbol(
                    Name: nameToken.Text,
                    Kind: SymbolKind.Field,
                    Range: ToRange(snapshot.Lines, definition.Span),
                    SelectionRange: ToRange(snapshot.Lines, nameToken.Span),
                    Detail: "Datos"));
            }
        }

        if (snapshot.ParseResult.Root.Execute is { } executeSection)
        {
            foreach (var definition in executeSection.Routines)
            {
                if (definition.Name is not { } nameToken || !routineNames.Add(nameToken.Text))
                {
                    continue;
                }

                var children = new List<DocumentSymbol>();
                foreach (var statement in definition.Body)
                {
                    if (statement is LabelStatementSyntax label)
                    {
                        children.Add(CreateLabelSymbol(snapshot, label.Label.Text, label.Label.Span));
                    }
                }

                routineSymbols.Add(CreateRoutineSymbol(
                    snapshot,
                    nameToken.Text,
                    definition.Span,
                    nameToken.Span,
                    definition.Run?.Parameters.Count ?? 0,
                    children));
            }
        }

        static void SortByPosition(List<DocumentSymbol> list) =>
            list.Sort(static (left, right) =>
            {
                int byLine = left.Range.Start.Line.CompareTo(right.Range.Start.Line);
                return byLine != 0
                    ? byLine
                    : left.Range.Start.Character.CompareTo(right.Range.Start.Character);
            });

        SortByPosition(dataSymbols);
        SortByPosition(routineSymbols);

        // Árbol pedido por la especificación de Fase 1B:
        // Proyecto → .data/.execute → rutinas → @etiquetas.
        var sections = new List<DocumentSymbol>(2);
        if (dataSymbols.Count > 0)
        {
            sections.Add(CreateSectionSymbol(snapshot, ".data", dataSymbols));
        }

        if (routineSymbols.Count > 0)
        {
            sections.Add(CreateSectionSymbol(snapshot, ".execute", routineSymbols));
        }

        if (sections.Count == 0)
        {
            return Array.Empty<DocumentSymbol>();
        }

        var projectName = snapshot.ParseResult.Root.ProjectName;
        var rootRange = new LspRange(
            new Position(0, 0),
            snapshot.Lines.ToPosition(snapshot.Text.Length));
        var projectSymbol = new DocumentSymbol(
            Name: projectName?.Text ?? "Proyecto",
            Kind: SymbolKind.Module,
            Range: rootRange,
            SelectionRange: projectName is { } rootNameToken
                ? ToRange(snapshot.Lines, rootNameToken.Span)
                : rootRange,
            Detail: "Proyecto",
            Children: sections);

        return new[] { projectSymbol };
    }

    private static DocumentSymbol CreateSectionSymbol(
        DocumentSnapshot snapshot,
        string name,
        IReadOnlyList<DocumentSymbol> children)
    {
        var first = children[0].Range;
        var last = children[children.Count - 1].Range;
        var range = new LspRange(first.Start, last.End);
        return new DocumentSymbol(
            Name: name,
            Kind: SymbolKind.Namespace,
            Range: range,
            SelectionRange: range,
            Detail: name == ".data" ? "Sección de datos" : "Sección de ejecución",
            Children: children);
    }

    /// <inheritdoc />
    public IReadOnlyList<LspCodeAction> GetCodeActions(
        string uri,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return GetCodeActionsCore(uri, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // El usuario sigue escribiendo: no hay acciones que ofrecer.
            return Array.Empty<LspCodeAction>();
        }
    }

    private IReadOnlyList<LspCodeAction> GetCodeActionsCore(
        string uri,
        CancellationToken cancellationToken)
    {
        var snapshot = store.GetSnapshot(uri, cancellationToken);
        if (snapshot is null)
        {
            return Array.Empty<LspCodeAction>();
        }

        var actions = new List<LspCodeAction>();
        foreach (var diagnostic in snapshot.Diagnostics)
        {
            if (!string.Equals(
                diagnostic.Code,
                DiagnosticIds.LegacyName,
                StringComparison.Ordinal))
            {
                continue;
            }

            int diagnosticStart = snapshot.Lines.ToOffset(diagnostic.Range.Start);
            int diagnosticEnd = snapshot.Lines.ToOffset(diagnostic.Range.End);
            Token? token = FindTokenForRange(snapshot, diagnosticStart, diagnosticEnd);
            if (token is null
                || !RegisterModel.TryGetLegacySuggestion(token.Text, out string suggestion))
            {
                continue;
            }

            var edit = new LspTextEdit(
                ToRange(snapshot.Lines, token.Span),
                suggestion);
            actions.Add(new LspCodeAction(
                $"Reemplazar '{token.Text}' por '{suggestion}'",
                new[] { edit },
                diagnostic.Code));
        }

        actions.AddRange(GetTestMigrationActions(snapshot));
        actions.AddRange(GetCompareMigrationActions(snapshot));
        actions.AddRange(GetAddMigrationActions(snapshot));
        actions.AddRange(GetTestBitActions(snapshot));
        actions.AddRange(GetPortIoActions(snapshot));
        return actions;
    }

    /// <inheritdoc />
    public IReadOnlyList<ContextualCommand> GetContextualCommands(
        string uri,
        Position position,
        CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            DocumentSnapshot? snapshot = store.GetSnapshot(uri, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return snapshot is null
                ? Array.Empty<ContextualCommand>()
                : ContextualCommandProvider.GetCommands(snapshot, position);
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<ContextualCommand>();
        }
    }

    private static IEnumerable<LspCodeAction> GetTestMigrationActions(DocumentSnapshot snapshot)
    {
        var diagnostics = snapshot.Diagnostics
            .Where(diagnostic => string.Equals(diagnostic.Code, DiagnosticIds.LegacyName, StringComparison.Ordinal))
            .Select(diagnostic => (
                Start: snapshot.Lines.ToOffset(diagnostic.Range.Start),
                End: snapshot.Lines.ToOffset(diagnostic.Range.End)))
            .ToArray();

        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (ActionStatementSyntax action in routine.Body.OfType<ActionStatementSyntax>())
            {
                if (action.Verb.Text != "test"
                    || !RegisterModel.TryResolve(action.Receiver, out var receiver)
                    || !receiver.IsGpr
                    || !diagnostics.Any(range => range.Start <= action.Span.End && range.End >= action.Span.Start)
                    || action.Arguments.Count != 1)
                {
                    continue;
                }

                string receiverText = GetSourceText(snapshot.Text, action.Receiver.Span);
                string argumentText = GetSourceText(snapshot.Text, action.Arguments[0].Span);
                string flags = "(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(";
                string replacement = string.Equals(receiverText, argumentText, StringComparison.Ordinal)
                    ? flags + argumentText + ")"
                    : flags + "value " + receiverText + " mask " + argumentText + ")";

                yield return new LspCodeAction(
                    "Migrar 'test' a la tupla explícita de frf",
                    new[] { new LspTextEdit(ToRange(snapshot.Lines, action.Span), replacement) },
                    DiagnosticIds.LegacyName);
            }
        }
    }

    /// <summary>
    /// Quick Fix de migración de <c>compare</c> (Decisión 0046): reemplaza
    /// <c>X.compare(Y)</c> por
    /// <c>(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(X with Y)</c>.
    /// </summary>
    private static IEnumerable<LspCodeAction> GetCompareMigrationActions(DocumentSnapshot snapshot)
    {
        var diagnostics = snapshot.Diagnostics
            .Where(diagnostic => string.Equals(diagnostic.Code, DiagnosticIds.LegacyName, StringComparison.Ordinal))
            .Select(diagnostic => (
                Start: snapshot.Lines.ToOffset(diagnostic.Range.Start),
                End: snapshot.Lines.ToOffset(diagnostic.Range.End)))
            .ToArray();

        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (ActionStatementSyntax action in routine.Body.OfType<ActionStatementSyntax>())
            {
                if (action.Verb.Text != "compare"
                    || !RegisterModel.TryResolve(action.Receiver, out var receiver)
                    || !receiver.IsGpr
                    || !diagnostics.Any(range => range.Start <= action.Span.End && range.End >= action.Span.Start)
                    || action.Arguments.Count != 1)
                {
                    continue;
                }

                string receiverText = GetSourceText(snapshot.Text, action.Receiver.Span);
                string argumentText = GetSourceText(snapshot.Text, action.Arguments[0].Span);
                string flags = "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(";
                string replacement = flags + receiverText + " with " + argumentText + ")";

                yield return new LspCodeAction(
                    "Migrar 'compare' a la tupla explícita de frf",
                    new[] { new LspTextEdit(ToRange(snapshot.Lines, action.Span), replacement) },
                    DiagnosticIds.LegacyName);
            }
        }
    }

    /// <summary>
    /// Quick Fix de migración de <c>add</c> (Decisión 0047): reemplaza
    /// <c>X.add(Y)</c> y <c>X.addWithCarry(Y)</c> por
    /// <c>(X; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(X plus Y [plus frf.carry])</c>.
    /// </summary>
    private static IEnumerable<LspCodeAction> GetAddMigrationActions(DocumentSnapshot snapshot)
    {
        var diagnostics = snapshot.Diagnostics
            .Where(diagnostic => string.Equals(diagnostic.Code, DiagnosticIds.LegacyName, StringComparison.Ordinal))
            .Select(diagnostic => (
                Start: snapshot.Lines.ToOffset(diagnostic.Range.Start),
                End: snapshot.Lines.ToOffset(diagnostic.Range.End)))
            .ToArray();

        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (ActionStatementSyntax action in routine.Body.OfType<ActionStatementSyntax>())
            {
                if (action.Verb.Text is not ("add" or "addWithCarry")
                    || !RegisterModel.TryResolve(action.Receiver, out var receiver)
                    || !receiver.IsGpr
                    || receiver.Index == 4
                    || !diagnostics.Any(range => range.Start <= action.Span.End && range.End >= action.Span.Start)
                    || action.Arguments.Count != 1)
                {
                    continue;
                }

                string receiverText = GetSourceText(snapshot.Text, action.Receiver.Span);
                string argumentText = GetSourceText(snapshot.Text, action.Arguments[0].Span);
                string flags = "(" + receiverText
                    + "; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add("
                    + receiverText + " plus " + argumentText;
                string replacement = action.Verb.Text == "addWithCarry"
                    ? flags + " plus frf.carry)"
                    : flags + ")";

                yield return new LspCodeAction(
                    action.Verb.Text == "addWithCarry"
                        ? "Migrar 'addWithCarry' a la tupla explícita de frf"
                        : "Migrar 'add' a la tupla explícita de frf",
                    new[] { new LspTextEdit(ToRange(snapshot.Lines, action.Span), replacement) },
                    DiagnosticIds.LegacyName);
            }
        }
    }

    private static IEnumerable<LspCodeAction> GetTestBitActions(DocumentSnapshot snapshot)
    {
        var diagnostics = snapshot.Diagnostics
            .Where(diagnostic => string.Equals(diagnostic.Code, DiagnosticIds.InvalidMagnitude, StringComparison.Ordinal))
            .Select(diagnostic => (
                Start: snapshot.Lines.ToOffset(diagnostic.Range.Start),
                End: snapshot.Lines.ToOffset(diagnostic.Range.End)))
            .ToArray();

        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (ActionStatementSyntax action in routine.Body.OfType<ActionStatementSyntax>())
            {
                if (action.Verb.Text != "test"
                    || action.Arguments.Count != 2
                    || action.Arguments[1] is not MagnitudeSyntax { Unit.Magnitude: MagnitudeKind.Bit } bit
                    || bit.Size.IntegerValue is < 32 or > 63
                    || !RegisterModel.TryResolve(action.Arguments[0], out var value)
                    || !value.IsGpr
                    || value.Bits != 64
                    || !diagnostics.Any(range => range.Start <= action.Span.End && range.End >= action.Span.Start))
                {
                    continue;
                }

                string registerText = GetSourceText(snapshot.Text, action.Arguments[0].Span);
                string replacement = registerText + $".testBit(bit:{bit.Size.IntegerValue})";
                yield return new LspCodeAction(
                    $"Convertir a testBit(bit:{bit.Size.IntegerValue}) (el resultado pasa a frf.carry)",
                    new[] { new LspTextEdit(ToRange(snapshot.Lines, action.Span), replacement) },
                    DiagnosticIds.InvalidMagnitude);
            }
        }
    }

    private static string GetSourceText(string text, CoreTextSpan span) =>
        span.Start >= 0 && span.End <= text.Length
            ? text.Substring(span.Start, span.Length)
            : string.Empty;

    /// <summary>
    /// Acciones rápidas de E/S por puertos (proposal-0038): migración de las
    /// formas retiradas <c>port.X.copy(...)</c> / <c>gpr0:N.copy(port.X)</c> a
    /// <c>port.outputIO</c>/<c>port.inputIO</c> y carga explícita de la
    /// dirección de puertos de 2 bytes en <c>gpr2</c>.
    /// </summary>
    private static IEnumerable<LspCodeAction> GetPortIoActions(DocumentSnapshot snapshot)
    {
        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (StatementSyntax statement in routine.Body)
            {
                if (statement is not ActionStatementSyntax action)
                {
                    continue;
                }

                LspCodeAction? portAction = action.Verb.Text switch
                {
                    "copy" => BuildLegacyPortCopyAction(snapshot, action),
                    "outputIO" or "inputIO" => BuildPortAddressLoadAction(snapshot, action),
                    _ => null,
                };

                if (portAction is not null)
                {
                    yield return portAction;
                }
            }
        }
    }

    /// <summary>
    /// Reescribe una forma retirada de <c>copy</c> con puertos a la cláusula
    /// canónica <c>address</c>/<c>value|into</c>; los puertos de 2 bytes añaden
    /// la carga explícita <c>gpr2.copy(port.X)</c> en la línea anterior.
    /// </summary>
    private static LspCodeAction? BuildLegacyPortCopyAction(
        DocumentSnapshot snapshot,
        ActionStatementSyntax action)
    {
        if (action.Arguments.Count != 1)
        {
            return null;
        }

        bool writing = action.Receiver is NamedPortSyntax;
        NamedPortSyntax? port = action.Receiver as NamedPortSyntax
            ?? action.Arguments[0] as NamedPortSyntax;
        if (port is null || !PortCatalog.TryGetEntry(port.Name.Text, out PortEntry entry))
        {
            return null;
        }

        // Solo las formas retiradas son migrables: la lectura antigua exige el
        // acumulador gpr0:8/16/32 como receptor y la escritura antigua su dato
        // en el acumulador. gprN.copy(port.X) con otro registro es la carga de
        // dirección vigente y no se toca.
        ExpressionSyntax accumulator = writing ? action.Arguments[0] : action.Receiver;
        if (!RegisterModel.TryResolve(accumulator, out var reference)
            || !reference.IsGpr
            || reference.Index != 0
            || reference.View is not (RegisterView.Low8 or RegisterView.Low16 or RegisterView.Low32))
        {
            return null;
        }

        if (!TryGetStatementIndent(snapshot, action, out string indent))
        {
            return null;
        }

        string operand = SnapshotText(snapshot, accumulator.Span);
        string address = entry.SupportsDirectAddress
            ? entry.QualifiedName
            : "gpr2:16";

        string verb = writing ? "outputIO" : "inputIO";
        string clause = writing ? "value" : "into";
        string statement = $"port.{verb}(address {address} {clause} {operand})";
        if (!entry.SupportsDirectAddress)
        {
            statement =
                $"{indent}gpr2.copy({entry.QualifiedName})\n"
                + $"{indent}{statement}";
        }

        return new LspCodeAction(
            writing
                ? $"Reescribir a port.outputIO(address {address} value …)"
                : $"Reescribir a port.inputIO(address {address} into …)",
            new[]
            {
                new LspTextEdit(ToRange(snapshot.Lines, action.Span), statement),
            },
            DiagnosticIds.LegacyName);
    }

    /// <summary>
    /// Ante un puerto de 2 bytes directo en <c>address</c>, inserta la carga
    /// <c>gpr2.copy(port.X)</c> encima de la sentencia y sustituye el operando
    /// por <c>gpr2:16</c>, conservando la cláusula de dato original.
    /// </summary>
    private static LspCodeAction? BuildPortAddressLoadAction(
        DocumentSnapshot snapshot,
        ActionStatementSyntax action)
    {
        if (action.Arguments.Count != 2
            || action.Arguments[0] is not NamedPortSyntax directPort
            || !PortCatalog.TryGetEntry(directPort.Name.Text, out PortEntry entry)
            || entry.SupportsDirectAddress
            || !TryGetStatementIndent(snapshot, action, out string indent))
        {
            return null;
        }

        // El rango cubre de la sentencia hasta el final del operando 'address';
        // la cláusula de dato ('value …'/'into …') se conserva tal cual.
        var range = new LspRange(
            snapshot.Lines.ToPosition(action.Span.Start),
            snapshot.Lines.ToPosition(action.Arguments[0].Span.End));

        string replacement =
            $"{indent}gpr2.copy({entry.QualifiedName})\n"
            + $"{indent}{action.Verb.Text}(address gpr2:16";

        return new LspCodeAction(
            $"Cargar {entry.QualifiedName} en gpr2 y usar address gpr2:16",
            new[] { new LspTextEdit(range, replacement) },
            DiagnosticIds.InvalidVerb);
    }

    /// <summary>
    /// Indentación de la línea de la sentencia. Solo se ofrecen acciones de
    /// reescritura cuando la sentencia inicia la línea (solo whitespace antes),
    /// para no partir líneas con contenido anterior.
    /// </summary>
    private static bool TryGetStatementIndent(
        DocumentSnapshot snapshot,
        ActionStatementSyntax action,
        out string indent)
    {
        indent = string.Empty;
        Position position = snapshot.Lines.ToPosition(action.Span.Start);
        int lineStart = snapshot.Lines.GetLineStart(position.Line);
        string prefix = snapshot.Text[lineStart..action.Span.Start];
        if (!string.IsNullOrEmpty(prefix) && !prefix.All(char.IsWhiteSpace))
        {
            return false;
        }

        indent = prefix;
        return true;
    }

    private static string SnapshotText(DocumentSnapshot snapshot, TextSpan span) =>
        snapshot.Text[span.Start..span.End];

    private static Token? FindTokenForRange(
        DocumentSnapshot snapshot,
        int rangeStart,
        int rangeEnd)
    {
        Token? containingToken = null;
        foreach (var token in snapshot.LexResult.Tokens)
        {
            if (token.Span.Start <= rangeStart && token.Span.End >= rangeEnd)
            {
                if (token.Span.Start == rangeStart && token.Span.End == rangeEnd)
                {
                    return token;
                }

                containingToken ??= token;
            }
            else if (token.Span.Start <= rangeStart && rangeStart < token.Span.End)
            {
                containingToken ??= token;
            }
        }

        return containingToken;
    }

    private static List<LocalRoutine> CollectRoutines(DocumentSnapshot snapshot)
    {
        var routines = new List<LocalRoutine>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (snapshot.SemanticResult is { } semantic)
        {
            foreach (var routine in semantic.Symbols.Routines)
            {
                if (routine.Name is not { Length: > 0 } name || !seen.Add(name))
                {
                    continue;
                }

                routines.Add(new LocalRoutine(name, routine.Parameters.Count));
            }
        }

        if (snapshot.ParseResult.Root.Execute is { } execute)
        {
            foreach (var definition in execute.Routines)
            {
                if (definition.Name is not { } nameToken || !seen.Add(nameToken.Text))
                {
                    continue;
                }

                routines.Add(new LocalRoutine(nameToken.Text, definition.Run?.Parameters.Count ?? 0));
            }
        }

        return routines;
    }

    private static List<LocalLabel> CollectLabels(DocumentSnapshot snapshot)
    {
        var labels = new List<LocalLabel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (snapshot.SemanticResult is { } semantic)
        {
            foreach (var routine in semantic.Symbols.Routines)
            {
                foreach (var label in semantic.Symbols.LabelsOf(routine).Values)
                {
                    if (seen.Add(label.Name))
                    {
                        labels.Add(new LocalLabel(label.Name));
                    }
                }
            }
        }

        if (snapshot.ParseResult.Root.Execute is { } execute)
        {
            foreach (var definition in execute.Routines)
            {
                foreach (var statement in definition.Body)
                {
                    if (statement is LabelStatementSyntax label && seen.Add(label.Label.Text))
                    {
                        labels.Add(new LocalLabel(label.Label.Text));
                    }
                }
            }
        }

        return labels;
    }

    private static string GetLinePrefix(DocumentSnapshot snapshot, Position position)
    {
        int line = Math.Clamp(position.Line, 0, snapshot.Lines.LineCount - 1);
        int lineStart = snapshot.Lines.GetLineStart(line);
        int lineEnd = snapshot.Lines.GetLineEnd(line);
        int offset = Math.Clamp(lineStart + Math.Max(0, position.Character), lineStart, lineEnd);
        return snapshot.Text.Substring(lineStart, offset - lineStart).TrimStart();
    }

    private static int FindTokenIndex(IReadOnlyList<Token> tokens, int offset)
    {
        int fallback = -1;

        for (int index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Kind == TokenKind.EndOfFile)
            {
                break;
            }

            if (token.Span.Start <= offset && offset < token.Span.End)
            {
                return index;
            }

            if (token.Span.End == offset)
            {
                fallback = index;
            }
        }

        return fallback;
    }

    private static string GetHoverWord(IReadOnlyList<Token> tokens, int index)
    {
        var token = tokens[index];

        if (token.Kind == TokenKind.Identifier &&
            index >= 2 &&
            tokens[index - 1].Kind == TokenKind.Dot &&
            tokens[index - 2].Kind == TokenKind.Identifier)
        {
            return tokens[index - 2].Text + "." + token.Text;
        }

        return token.Text;
    }

    /// <summary>
    /// Hover de documentación externa: entrega tanto el Markdown de respaldo
    /// como la tarjeta estructurada <see cref="FdocCard"/> para la IDE.
    /// </summary>
    private static Hover? TryCreateFdocHover(FdocCatalog docs, string canonicalKey, LspRange range)
    {
        string markdown = docs.Format(canonicalKey);
        return string.IsNullOrEmpty(markdown)
            ? null
            : new Hover(MarkupContent.Markdown(markdown), range, docs.GetCard(canonicalKey));
    }

    private static Hover CreateHover(LspCompletionItem item, FdocCatalog docs)
    {
        string? canonicalKey = FdocKeys.ForCompletionItem(item);
        if (canonicalKey is not null)
        {
            string fdoc = docs.Format(canonicalKey);
            if (!string.IsNullOrEmpty(fdoc))
            {
                return new Hover(
                    MarkupContent.Markdown(fdoc),
                    Fdoc: docs.GetCard(canonicalKey),
                    Metadata: item.Metadata);
            }
        }

        string markdown = item.Documentation?.Value ?? $"**{item.Label}**\n\n{item.Detail}";
        if (item.Metadata is { } metadata)
        {
            var rows = new List<string>
            {
                $"- **Categoría:** {metadata.Category}",
                $"- **Firma:** `{metadata.Signature}`",
            };

            // Las filas sin datos se omiten: la tarjeta no muestra relleno
            // (Decisión 0033).
            if (!string.IsNullOrWhiteSpace(metadata.Modifies))
            {
                rows.Add($"- **Modifica:** {metadata.Modifies}");
            }

            if (!string.IsNullOrWhiteSpace(metadata.FlagsAffected))
            {
                rows.Add($"- **Banderas:** {metadata.FlagsAffected}");
            }

            markdown += "\n\n---\n" + string.Join("\n", rows);
        }

        return new Hover(MarkupContent.Markdown(markdown));
    }

    private static Hover? GetSymbolHover(DocumentSnapshot snapshot, string name)
    {
        if (snapshot.SemanticResult is not { } semantic)
        {
            return null;
        }

        if (semantic.Symbols.TryGetData(name, out var data))
        {
            string markdown = $"**{data.Name}**\n\n---\n- **Categoría:** Datos\n- **Capacidad:** {data.ByteSize} bytes ({data.BitSize} bits)";
            return new Hover(MarkupContent.Markdown(markdown));
        }

        if (semantic.Symbols.TryGetRoutine(name, out var routine))
        {
            string markdown = $"**{routine.DisplayName}**\n\n---\n- **Categoría:** Rutina\n- **Parámetros:** {routine.Parameters.Count}";
            return new Hover(MarkupContent.Markdown(markdown));
        }

        foreach (var scope in semantic.Symbols.Routines)
        {
            if (semantic.Symbols.LabelsOf(scope).TryGetValue(name, out var label))
            {
                string markdown = $"**{label.Name}**\n\n---\n- **Categoría:** Etiqueta local\n- **Rutina:** {scope.DisplayName}";
                return new Hover(MarkupContent.Markdown(markdown));
            }
        }

        return null;
    }

    private static LspCompletionItem CreateRoutineItem(LocalRoutine routine, bool callContext)
    {
        string detail = callContext
            ? $"Rutina de usuario: {routine.Name}"
            : $"Rutina: {routine.Name}";

        string documentation = callContext
            ? $"Invocación a la rutina definida `{routine.Name}`."
            : $"Rutina definida en el código actual: `{routine.Name}`.";

        string inputs = routine.ParameterCount switch
        {
            0 => "Ninguno",
            1 => "1 parámetro",
            _ => $"{routine.ParameterCount} parámetros",
        };

        return new LspCompletionItem(
            Label: routine.Name,
            Kind: CompletionItemKind.Function,
            Detail: detail,
            Documentation: MarkupContent.Markdown(documentation),
            InsertText: routine.Name,
            SortText: $"00_{routine.Name}",
            Metadata: new FluentItemMetadata(
                Category: "Directivas",
                Signature: $"routine {routine.Name}",
                Description: "Subrutina de usuario declarada en el programa.",
                Inputs: inputs,
                Modifies: "Stack, gpr0 (retorno)",
                Returns: "gpr0"));
    }

    private static LspCompletionItem CreateLabelItem(LocalLabel label) =>
        new(
            Label: label.Name,
            Kind: CompletionItemKind.Reference,
            Detail: $"Etiqueta local de salto: {label.Name}",
            Documentation: MarkupContent.Markdown($"Etiqueta local `{label.Name}` definida en el código."),
            InsertText: label.Name,
            SortText: $"00_{label.Name}",
            Metadata: new FluentItemMetadata(
                Category: "Flujo",
                Signature: $"{label.Name}:",
                Description: "Punto de anclaje de flujo local.",
                Inputs: "Ninguno",
                Modifies: "ipr",
                Returns: "Destino de salto"));

    private static DocumentSymbol CreateRoutineSymbol(
        DocumentSnapshot snapshot,
        string name,
        TextSpan span,
        TextSpan selectionSpan,
        int parameterCount,
        IReadOnlyList<DocumentSymbol> children) =>
        new(
            Name: name,
            Kind: SymbolKind.Function,
            Range: ToRange(snapshot.Lines, span),
            SelectionRange: ToRange(snapshot.Lines, selectionSpan),
            Detail: $"Rutina · {parameterCount} parámetros",
            Children: children.Count == 0 ? null : children);

    private static DocumentSymbol CreateLabelSymbol(DocumentSnapshot snapshot, string name, TextSpan span) =>
        new(
            Name: name,
            Kind: SymbolKind.Field,
            Range: ToRange(snapshot.Lines, span),
            SelectionRange: ToRange(snapshot.Lines, span),
            Detail: "Etiqueta local");

    private static LspRange ToRange(DocumentLines lines, TextSpan span) =>
        new(lines.ToPosition(span.Start), lines.ToPosition(span.End));

    private sealed record LocalRoutine(string Name, int ParameterCount);

    private sealed record LocalLabel(string Name);
}
