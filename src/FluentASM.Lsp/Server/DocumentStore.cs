using System.Collections.Concurrent;
using FluentASM.Core.Diagnostics;
using FluentASM.Core.Semantics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;
using FluentASM.Lsp.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using LspDiagnosticSeverity = FluentASM.Lsp.Protocol.DiagnosticSeverity;

namespace FluentASM.Lsp.Server;

/// <summary>
/// Almacén versionado de documentos LSP. Mantiene un snapshot por URI y ejecuta
/// el pipeline <c>Lexer → Parser → SemanticAnalyzer</c> una sola vez por versión,
/// descartando cualquier análisis que quede obsoleto mientras se calcula.
/// </summary>
/// <remarks>
/// El registro estructurado es opcional: si no se inyecta un
/// <see cref="ILoggerFactory"/>, el almacén funciona con
/// <see cref="NullLogger"/> y no escribe en ningún sumidero.
/// </remarks>
public sealed class DocumentStore
{
    private readonly ConcurrentDictionary<string, DocumentState> documents = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string[]> groups = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<DocumentStore> logger;

    /// <summary>
    /// Revisión global de textos y grupos. Un snapshot de un documento agrupado
    /// solo se reutiliza si ningún miembro del grupo cambió desde que se calculó.
    /// </summary>
    private long revision;

    /// <summary>Crea un almacén sin registro estructurado.</summary>
    public DocumentStore()
        : this(null)
    {
    }

    /// <summary>
    /// Crea un almacén que registra los fallos internos del pipeline y los
    /// análisis descartados por obsolescencia.
    /// </summary>
    /// <param name="loggerFactory">Fábrica de registro; puede ser <c>null</c>.</param>
    public DocumentStore(ILoggerFactory? loggerFactory)
    {
        logger = loggerFactory?.CreateLogger<DocumentStore>()
            ?? NullLogger<DocumentStore>.Instance;
    }

    /// <summary>Abre o reemplaza un documento.</summary>
    public void Open(string uri, string text, int version = 1) => SetDocument(uri, text, version);

    /// <summary>Actualiza el contenido de un documento abierto.</summary>
    public void Update(string uri, string text, int version = 1) => SetDocument(uri, text, version);

    /// <summary>Cierra un documento y libera su snapshot.</summary>
    public bool Close(string uri)
    {
        if (!documents.TryRemove(uri, out var state))
        {
            logger.LogDebug("Cierre ignorado: {Uri} no estaba abierto.", uri);
            return false;
        }

        lock (state.Gate)
        {
            state.Document = null;
            state.Snapshot = null;
        }

        logger.LogDebug("Documento cerrado: {Uri}.", uri);
        return true;
    }

    /// <summary>
    /// Declara el grupo de fuentes que se analiza junto al documento indicado.
    /// El grupo comparte una única composición semántica: los símbolos de las
    /// demás fuentes se resuelven y solo se publican en este documento los
    /// diagnósticos cuya ubicación le pertenece.
    /// </summary>
    /// <param name="documentUri">URI del documento que activa el grupo.</param>
    /// <param name="sourceUris">
    /// URIs de todas las fuentes del grupo, en orden de composición. Si
    /// <paramref name="documentUri"/> no aparece, se añade al final.
    /// </param>
    public void SetDocumentGroup(string documentUri, IReadOnlyList<string> sourceUris)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentUri);
        ArgumentNullException.ThrowIfNull(sourceUris);

        var members = new List<string>(sourceUris.Count + 1);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string uri in sourceUris)
        {
            if (!string.IsNullOrWhiteSpace(uri) && seen.Add(uri))
            {
                members.Add(uri);
            }
        }

        if (seen.Add(documentUri))
        {
            members.Add(documentUri);
        }

        RemoveGroupsIntersecting(seen);
        string[] group = [.. members];
        foreach (string member in group)
        {
            groups[member] = group;
        }

        Interlocked.Increment(ref revision);
        logger.LogDebug(
            "Grupo de documentos actualizado para {Uri}: {Miembros} fuente(s).",
            documentUri,
            group.Length);
    }

    /// <summary>
    /// Elimina el grupo al que pertenece el documento, si existe. Los demás
    /// documentos del grupo dejan de analizarse junto a él.
    /// </summary>
    /// <param name="documentUri">URI de cualquier miembro del grupo.</param>
    public void ClearDocumentGroup(string documentUri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentUri);

        if (!groups.TryGetValue(documentUri, out string[]? members))
        {
            return;
        }

        foreach (string member in members)
        {
            groups.TryRemove(member, out _);
        }

        Interlocked.Increment(ref revision);
        logger.LogDebug("Grupo de documentos eliminado para {Uri}.", documentUri);
    }

    /// <summary>Elimina todos los grupos de documentos registrados.</summary>
    public void ClearDocumentGroups()
    {
        groups.Clear();
        Interlocked.Increment(ref revision);
    }

    private void RemoveGroupsIntersecting(IReadOnlySet<string> members)
    {
        var stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in groups)
        {
            if (members.Contains(pair.Key)
                || pair.Value.Any(members.Contains))
            {
                stale.Add(pair.Key);
            }
        }

        foreach (string member in stale)
        {
            groups.TryRemove(member, out _);
        }
    }

    private IReadOnlyList<string>? GetDocumentGroup(string uri) =>
        groups.TryGetValue(uri, out string[]? members) ? members : null;

    /// <summary>Devuelve el texto vigente del documento, o <c>null</c> si no está abierto.</summary>
    public string? GetText(string uri)
    {
        if (!documents.TryGetValue(uri, out var state))
        {
            return null;
        }

        lock (state.Gate)
        {
            return state.Document?.Text;
        }
    }

    /// <summary>
    /// Devuelve el snapshot vigente del documento, calculándolo si aún no existe
    /// para la versión actual. Si aparece una versión más reciente durante el
    /// análisis, el resultado obsoleto se descarta y se reintenta.
    /// </summary>
    public DocumentSnapshot? GetSnapshot(string uri, CancellationToken cancellationToken = default)
    {
        if (!documents.TryGetValue(uri, out var state))
        {
            return null;
        }

        IReadOnlyList<string>? group = GetDocumentGroup(uri);
        bool grouped = group is { Count: > 1 };
        long groupRevision = grouped ? Volatile.Read(ref revision) : 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            TextDocumentItem document;
            lock (state.Gate)
            {
                if (state.Document is null)
                {
                    return null;
                }

                document = state.Document;
                if (state.Snapshot is { } cached
                    && cached.Version == document.Version
                    && (!grouped || state.SnapshotRevision == groupRevision))
                {
                    return cached;
                }
            }

            state.AnalysisGate.Wait(cancellationToken);
            try
            {
                // Otra llamada pudo completar el análisis mientras se esperaba el turno.
                lock (state.Gate)
                {
                    if (state.Document is null)
                    {
                        return null;
                    }

                    if (state.Snapshot is { } completed
                        && completed.Version == state.Document.Version
                        && (!grouped || state.SnapshotRevision == groupRevision))
                    {
                        return completed;
                    }

                    document = state.Document;
                }

                var snapshot = Build(document, group, cancellationToken);

                lock (state.Gate)
                {
                    if (state.Document is null)
                    {
                        return null;
                    }

                    if (state.Document.Version == document.Version &&
                        string.Equals(state.Document.Text, document.Text, StringComparison.Ordinal))
                    {
                        state.Snapshot = snapshot;
                        state.SnapshotRevision = grouped ? groupRevision : 0;
                        return snapshot;
                    }

                    logger.LogDebug(
                        "Snapshot descartado por obsolescencia en {Uri}: analizada v{Analizada}, vigente v{Vigente}.",
                        uri,
                        document.Version,
                        state.Document.Version);
                }
            }
            finally
            {
                state.AnalysisGate.Release();
            }
        }
    }

    /// <summary>Diagnósticos LSP de la versión vigente.</summary>
    public IReadOnlyList<LspDiagnostic> GetDiagnostics(string uri, CancellationToken cancellationToken = default)
    {
        var snapshot = GetSnapshot(uri, cancellationToken);
        return snapshot is null ? Array.Empty<LspDiagnostic>() : snapshot.Diagnostics;
    }

    /// <summary>Tokens clasificados para el resaltado de la versión vigente.</summary>
    public IReadOnlyList<HighlightToken> GetHighlightTokens(string uri, CancellationToken cancellationToken = default)
    {
        var snapshot = GetSnapshot(uri, cancellationToken);
        return snapshot is null ? Array.Empty<HighlightToken>() : snapshot.HighlightTokens;
    }

    private void SetDocument(string uri, string text, int version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        ArgumentNullException.ThrowIfNull(text);

        var state = documents.GetOrAdd(uri, static _ => new DocumentState());

        lock (state.Gate)
        {
            if (state.Document is { } current && string.Equals(current.Text, text, StringComparison.Ordinal))
            {
                return;
            }

            int effectiveVersion = version;
            if (state.Document is { } previous && effectiveVersion <= previous.Version)
            {
                // El IDE puede reenviar la misma versión al sincronizar; nunca se
                // reutiliza un snapshot de un texto distinto.
                effectiveVersion = previous.Version + 1;
            }

            state.Document = new TextDocumentItem(uri, "fluentasm", effectiveVersion, text);
            state.Snapshot = null;

            Interlocked.Increment(ref revision);
            logger.LogDebug(
                "Documento sincronizado: {Uri} v{Version} ({Length} caracteres).",
                uri,
                effectiveVersion,
                text.Length);
        }
    }

    private DocumentSnapshot Build(
        TextDocumentItem document,
        IReadOnlyList<string>? group,
        CancellationToken cancellationToken)
    {
        if (group is not { Count: > 1 })
        {
            return BuildSingle(document, cancellationToken);
        }

        return BuildComposed(document, group, cancellationToken);
    }

    private DocumentSnapshot BuildSingle(TextDocumentItem document, CancellationToken cancellationToken)
    {
        var lines = new DocumentLines(document.Text);
        var bag = new DiagnosticBag();
        string? analysisError = null;

        logger.LogDebug(
            "Analizando {Uri} v{Version} ({Length} caracteres).",
            document.Uri,
            document.Version,
            document.Text.Length);

        LexResult lexResult;
        try
        {
            lexResult = Lexer.Tokenize(document.Text, document.Uri, bag);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            analysisError = ex.Message;
            lexResult = new LexResult(Array.Empty<Token>(), bag);
            logger.LogError(
                ex,
                "Fallo en la fase {Fase} para {Uri} v{Version}.",
                "Lexer",
                document.Uri,
                document.Version);
        }

        cancellationToken.ThrowIfCancellationRequested();

        ParseResult parseResult;
        try
        {
            parseResult = Parser.Parse(lexResult.Tokens, bag);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            analysisError ??= ex.Message;
            parseResult = new ParseResult(
                new CompilationUnitSyntax(null, null, null, null, new TextSpan(0, document.Text.Length)),
                bag);
            logger.LogError(
                ex,
                "Fallo en la fase {Fase} para {Uri} v{Version}.",
                "Parser",
                document.Uri,
                document.Version);
        }

        cancellationToken.ThrowIfCancellationRequested();

        SemanticResult? semanticResult = null;
        try
        {
            semanticResult = SemanticAnalyzer.Analyze(parseResult.Root, bag);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            analysisError ??= ex.Message;
            logger.LogError(
                ex,
                "Fallo en la fase {Fase} para {Uri} v{Version}.",
                "SemanticAnalyzer",
                document.Uri,
                document.Version);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var diagnostics = DiagnosticTranslator.Translate(bag, lines, document.Text.Length);
        if (analysisError is not null)
        {
            var internalDiagnostics = new List<LspDiagnostic>
            {
                new(
                    new LspRange(Position.Zero, Position.Zero),
                    LspDiagnosticSeverity.Error,
                    $"Error interno en análisis LSP: {analysisError}"),
            };
            internalDiagnostics.AddRange(diagnostics);
            diagnostics = internalDiagnostics;
        }

        var highlightTokens = TokenClassifier.Classify(
            document.Text,
            lexResult.Tokens,
            lexResult.Comments,
            lines,
            semanticResult);

        logger.LogDebug(
            "Análisis completado para {Uri} v{Version}: {Diagnosticos} diagnóstico(s), {Tokens} token(s) resaltados.",
            document.Uri,
            document.Version,
            diagnostics.Count,
            highlightTokens.Count);

        return new DocumentSnapshot
        {
            Uri = document.Uri,
            Version = document.Version,
            Text = document.Text,
            Lines = lines,
            LexResult = lexResult,
            ParseResult = parseResult,
            SemanticResult = semanticResult,
            Diagnostics = diagnostics,
            HighlightTokens = highlightTokens,
            AnalysisError = analysisError,
        };
    }

    private DocumentSnapshot BuildComposed(
        TextDocumentItem document,
        IReadOnlyList<string> group,
        CancellationToken cancellationToken)
    {
        var lines = new DocumentLines(document.Text);
        var ownBag = new DiagnosticBag();
        var semanticBag = new DiagnosticBag();
        var roots = new List<CompilationUnitSyntax>(group.Count);
        LexResult? ownLexResult = null;
        ParseResult? ownParseResult = null;
        string? analysisError = null;

        foreach (string uri in group)
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool isCurrent = string.Equals(uri, document.Uri, StringComparison.OrdinalIgnoreCase);
            string? text = isCurrent ? document.Text : GetText(uri);
            if (text is null)
            {
                continue;
            }

            var bag = isCurrent ? ownBag : new DiagnosticBag();

            LexResult lexResult;
            try
            {
                lexResult = Lexer.Tokenize(text, uri, bag);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (isCurrent)
                {
                    analysisError ??= ex.Message;
                }

                logger.LogError(
                    ex,
                    "Fallo en la fase {Fase} para {Uri}.",
                    "Lexer",
                    uri);
                continue;
            }

            ParseResult parseResult;
            try
            {
                parseResult = Parser.Parse(lexResult.Tokens, bag);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (isCurrent)
                {
                    analysisError ??= ex.Message;
                }

                logger.LogError(
                    ex,
                    "Fallo en la fase {Fase} para {Uri}.",
                    "Parser",
                    uri);
                continue;
            }

            roots.Add(parseResult.Root);
            if (isCurrent)
            {
                ownLexResult = lexResult;
                ownParseResult = parseResult;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (ownLexResult is null || ownParseResult is null || roots.Count == 0)
        {
            return BuildSingle(document, cancellationToken);
        }

        SemanticResult? semanticResult = null;
        try
        {
            semanticResult = SemanticAnalyzer.Analyze(SourceComposer.Combine(roots), semanticBag);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            analysisError ??= ex.Message;
            logger.LogError(
                ex,
                "Fallo en la fase {Fase} para {Uri} v{Version}.",
                "SemanticAnalyzer",
                document.Uri,
                document.Version);
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Los diagnósticos léxicos y sintácticos del documento ya están en su
        // bolsa; del análisis semántico solo se publican los que apuntan a este
        // archivo (o los globales sin ubicación).
        var relevant = new List<Diagnostic>(ownBag.Count + semanticBag.Count);
        relevant.AddRange(ownBag.Items);
        foreach (Diagnostic diagnostic in semanticBag.Items)
        {
            if (diagnostic.Location is not { } location || MatchesDocument(location.FilePath, document.Uri))
            {
                relevant.Add(diagnostic);
            }
        }

        var diagnostics = DiagnosticTranslator.Translate(relevant, lines, document.Text.Length);
        if (analysisError is not null)
        {
            var internalDiagnostics = new List<LspDiagnostic>
            {
                new(
                    new LspRange(Position.Zero, Position.Zero),
                    LspDiagnosticSeverity.Error,
                    $"Error interno en análisis LSP: {analysisError}"),
            };
            internalDiagnostics.AddRange(diagnostics);
            diagnostics = internalDiagnostics;
        }

        var highlightTokens = TokenClassifier.Classify(
            document.Text,
            ownLexResult.Tokens,
            ownLexResult.Comments,
            lines,
            semanticResult);

        logger.LogDebug(
            "Análisis agrupado completado para {Uri} v{Version}: {Fuentes} fuente(s), {Diagnosticos} diagnóstico(s), {Tokens} token(s) resaltados.",
            document.Uri,
            document.Version,
            roots.Count,
            diagnostics.Count,
            highlightTokens.Count);

        return new DocumentSnapshot
        {
            Uri = document.Uri,
            Version = document.Version,
            Text = document.Text,
            Lines = lines,
            LexResult = ownLexResult,
            ParseResult = ownParseResult,
            SemanticResult = semanticResult,
            Diagnostics = diagnostics,
            HighlightTokens = highlightTokens,
            AnalysisError = analysisError,
        };
    }

    private static bool MatchesDocument(string? locationPath, string documentUri)
    {
        if (string.IsNullOrWhiteSpace(locationPath))
        {
            return false;
        }

        if (string.Equals(locationPath, documentUri, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(
            NormalizePath(locationPath),
            NormalizePath(documentUri),
            StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? parsed) && parsed.IsFile)
        {
            return Path.GetFullPath(parsed.LocalPath);
        }

        return Path.IsPathRooted(value) ? Path.GetFullPath(value) : value;
    }

    private sealed class DocumentState
    {
        public object Gate { get; } = new();

        /// <summary>
        /// Serializa el pipeline de análisis: como máximo uno en vuelo por
        /// documento. La espera respeta el token de cancelación para que una
        /// solicitud obsoleta de completado no bloquee el hilo de interfaz.
        /// </summary>
        public SemaphoreSlim AnalysisGate { get; } = new(1, 1);

        public TextDocumentItem? Document { get; set; }

        public DocumentSnapshot? Snapshot { get; set; }

        /// <summary>Revisión global del grupo con la que se calculó el snapshot.</summary>
        public long SnapshotRevision { get; set; }
    }
}
