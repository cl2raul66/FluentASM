using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FluentASM.Core.Catalog;
using FluentASM.Core.Semantics;
using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;
using FluentASM.Lsp.Catalog;
using FluentASM.Lsp.Protocol;
using FluentASM.Lsp.Server;
using CoreTextSpan = FluentASM.Core.Diagnostics.TextSpan;

namespace FluentASM.Lsp.Completion;

/// <summary>
/// Proveedor contextual de autocompletado. Decide el estado del lenguaje a
/// partir de los tokens, el AST y la tabla de símbolos; los miembros y formas
/// insertables provienen exclusivamente del catálogo canónico de Core.
/// </summary>
internal static class ContextualCompletionProvider
{
    public static CompletionList GetCompletions(
        DocumentSnapshot snapshot,
        Position position,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        int offset = snapshot.Lines.ToOffset(position);
        var analysis = Analyze(snapshot, offset);
        cancellationToken.ThrowIfCancellationRequested();

        if (analysis.Kind == CompletionKind.None)
        {
            return new CompletionList(
                IsIncomplete: false,
                Items: Array.Empty<LspCompletionItem>(),
                ReplaceRange: null,
                Context: analysis.ContextLabel,
                Caret: position,
                Version: snapshot.Version);
        }

        IReadOnlyList<Candidate> candidates = CreateCandidates(snapshot, analysis);
        cancellationToken.ThrowIfCancellationRequested();

        var matches = candidates
            .Select(candidate => (Candidate: candidate, Score: MatchScore(candidate, analysis.PrefixText)))
            .Where(entry => entry.Score >= 0)
            .OrderBy(entry => entry.Score)
            .ThenBy(entry => entry.Candidate.SortText, StringComparer.Ordinal)
            .ThenBy(entry => entry.Candidate.Label, StringComparer.Ordinal)
            .Select(entry => entry.Candidate)
            .ToList();

        var range = new LspRange(
            snapshot.Lines.ToPosition(analysis.ReplaceStart),
            snapshot.Lines.ToPosition(analysis.ReplaceEnd));

        var items = new List<LspCompletionItem>(matches.Count);
        foreach (Candidate candidate in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string insertion = candidate.InsertText;
            (int caretOffset, bool isSnippet) = FindSnippetCaret(insertion);

            items.Add(new LspCompletionItem(
                Label: candidate.Label,
                Kind: candidate.Kind,
                Detail: candidate.Detail,
                Documentation: candidate.Documentation,
                InsertText: insertion,
                FilterText: candidate.FilterText,
                SortText: candidate.SortText,
                Metadata: candidate.Metadata,
                TextEdit: new LspTextEdit(range, insertion),
                Category: candidate.Category,
                CaretOffset: caretOffset,
                InsertTextFormat: isSnippet ? InsertTextFormat.Snippet : InsertTextFormat.PlainText));
        }

        return new CompletionList(
            IsIncomplete: false,
            Items: items,
            ReplaceRange: range,
            Context: analysis.ContextLabel,
            Caret: position,
            Version: snapshot.Version);
    }

    private static (int CaretOffset, bool IsSnippet) FindSnippetCaret(string insertion)
    {
        int firstEditable = int.MaxValue;
        int finalCaret = -1;

        for (int index = 0; index < insertion.Length; index++)
        {
            if (insertion[index] != '$' || index + 1 >= insertion.Length)
            {
                continue;
            }

            int number = -1;
            if (insertion[index + 1] == '{')
            {
                int close = insertion.IndexOf('}', index + 2);
                if (close > index + 2)
                {
                    string body = insertion[(index + 2)..close];
                    int colon = body.IndexOf(':');
                    if (int.TryParse(colon < 0 ? body : body[..colon], out int named)
                        && named is >= 0 and <= 9)
                    {
                        number = named;
                    }
                }
            }
            else if (char.IsAsciiDigit(insertion[index + 1]))
            {
                number = insertion[index + 1] - '0';
            }

            if (number == 0)
            {
                finalCaret = index;
            }
            else if (number > 0 && index < firstEditable)
            {
                firstEditable = index;
            }
        }

        if (firstEditable != int.MaxValue)
        {
            return (firstEditable, true);
        }

        return finalCaret >= 0
            ? (finalCaret, true)
            : (insertion.Length, false);
    }

    private static CompletionAnalysis Analyze(DocumentSnapshot snapshot, int offset)
    {
        var tokens = snapshot.LexResult.Tokens;
        if (TryAnalyzeGprSliceCompletion(snapshot, tokens, offset, out CompletionAnalysis? sliceAnalysis))
        {
            return sliceAnalysis!;
        }

        if (IsInsideNonCodeLiteral(snapshot, offset))
        {
            return CompletionAnalysis.None;
        }

        PrefixInfo prefix = GetPrefix(snapshot.Text, snapshot.LexResult.Tokens, offset);
        var delimiters = BuildDelimiterStack(tokens, offset);
        SectionInfo section = GetSectionInfo(tokens, offset);
        int braceDepth = GetBraceDepth(tokens, offset);

        RoutineScope scope = FindRoutineScope(snapshot, offset);
        int? memberDot = FindMemberDot(
            snapshot.Text,
            tokens,
            snapshot.LexResult.Comments,
            prefix,
            offset);

        if (prefix.Text.StartsWith("@", StringComparison.Ordinal))
        {
            bool isDeclaration = IsLabelDeclarationPosition(snapshot.Text, prefix);
            return CompletionAnalysis.Label(
                prefix,
                scope,
                isDeclaration ? "Etiqueta local · declaración" : "Etiqueta local",
                isDeclaration);
        }

        if (memberDot.HasValue)
        {
            if (IsTopLevelDot(tokens, memberDot.Value))
            {
                return CompletionAnalysis.Root(prefix, scope, section, hasLeadingDot: true, "Raíz");
            }

            ReceiverPath? path = GetReceiverPath(tokens, memberDot.Value);
            if (path is null)
            {
                return CompletionAnalysis.None;
            }

            // Un punto abre un contexto de miembro. Si el receptor no es
            // válido en el type-state actual, no se degrada a root ni se
            // mezclan miembros de otra sección.
            return AnalyzeReceiver(
                snapshot,
                path,
                prefix,
                scope,
                section,
                tokens,
                delimiters,
                braceDepth,
                memberDot.Value) ?? CompletionAnalysis.None;
        }

        if (delimiters.Count > 0)
        {
            DelimiterFrame frame = delimiters[^1];
            if (frame.Kind == TokenKind.OpenBracket)
            {
                if (IsPortBracket(tokens, frame.TokenIndex))
                {
                    return CompletionAnalysis.PortAddress(prefix, scope, "Puerto · dirección");
                }

                bool hasExplicitCapacity = TryGetMemoryCapacity(
                    tokens,
                    frame.TokenIndex,
                    out _);
                return CompletionAnalysis.Memory(
                    prefix,
                    scope,
                    "Memoria",
                    hasExplicitCapacity);
            }

            if (frame.Kind == TokenKind.OpenAngle)
            {
                // Una vez escrito `bit:` o `byte:` el cursor está en el tamaño;
                // volver a ofrecer unidades produciría `byte:byte:N`.
                if (HasColonBetween(tokens, frame.TokenIndex, offset))
                {
                    return CompletionAnalysis.None;
                }

                MagnitudeUnitKind magnitudeKind = GetMagnitudeUnitKind(tokens, frame.TokenIndex);
                return CompletionAnalysis.Magnitude(prefix, scope, "Magnitud", magnitudeKind);
            }

            if (frame.Kind == TokenKind.OpenParen)
            {
                string? method = GetMethodName(tokens, frame.TokenIndex);
                if (!string.IsNullOrEmpty(method))
                {
                    CompletionAnalysis? argument = AnalyzeMethod(
                        snapshot,
                        tokens,
                        delimiters,
                        frame.TokenIndex,
                        method,
                        prefix,
                        scope,
                        section);
                    if (argument is not null)
                    {
                        return argument;
                    }
                }
            }
        }

        if (scope.Definition is not null)
        {
            if (scope.IsInBody)
            {
                return CompletionAnalysis.RoutineBody(prefix, scope, "Rutina · cuerpo");
            }

            return CompletionAnalysis.RoutineDescriptor(prefix, scope, "Rutina · contrato");
        }

        // En el nivel superior se completan constructores encadenables, no
        // miembros de la última sección que ya terminó.
        if (delimiters.Count == 0)
        {
            return CompletionAnalysis.Root(prefix, scope, section, hasLeadingDot: false, "Raíz");
        }

        if (section.Kind == SectionKind.Data)
        {
            return CompletionAnalysis.Data(prefix, scope, ".data");
        }

        if (section.Kind == SectionKind.Execute)
        {
            return braceDepth >= 2
                ? CompletionAnalysis.RoutinesBlock(prefix, scope, ".execute · rutinas")
                : CompletionAnalysis.Execute(prefix, scope, ".execute");
        }

        return CompletionAnalysis.Root(prefix, scope, section, hasLeadingDot: false, "Raíz");
    }

    private static bool TryAnalyzeGprSliceCompletion(
        DocumentSnapshot snapshot,
        IReadOnlyList<Token> tokens,
        int offset,
        out CompletionAnalysis? analysis)
    {
        analysis = null;
        int last = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            Token candidate = tokens[index];
            if (candidate.Kind == TokenKind.EndOfFile || candidate.Span.Start >= offset)
            {
                break;
            }

            last = index;
        }

        if (last < 1)
        {
            return false;
        }

        Token token = tokens[last];
        int colonIndex;
        PrefixInfo prefix;
        if (token.Kind == TokenKind.Colon)
        {
            colonIndex = last;
            prefix = new PrefixInfo(string.Empty, offset, offset);
        }
        else if (token.Kind == TokenKind.Integer && tokens[last - 1].Kind == TokenKind.Colon)
        {
            colonIndex = last - 1;
            int length = Math.Clamp(offset - token.Span.Start, 0, token.Text.Length);
            prefix = new PrefixInfo(token.Text[..length], token.Span.Start, offset);
        }
        else
        {
            return false;
        }

        if (colonIndex < 1)
        {
            return false;
        }

        Token baseToken = tokens[colonIndex - 1];
        if (!IsIdentifierToken(baseToken.Kind) ||
            !RegisterModel.TryGetGprIndex(baseToken.Text, out int gprIndex) ||
            gprIndex < 0 ||
            gprIndex >= LanguageCatalog.Gprs.Count)
        {
            return false;
        }

        RoutineScope scope = FindRoutineScope(snapshot, offset);
        if (!scope.IsInBody)
        {
            return false;
        }

        GprDescriptor descriptor = LanguageCatalog.Gprs[gprIndex];
        SectionInfo section = GetSectionInfo(tokens, offset);
        var path = new ReceiverPath(descriptor.Name, Array.Empty<string>());
        analysis = CompletionAnalysis.Member(
            prefix,
            scope,
            descriptor.Name,
            "GprSlice",
            descriptor.Name + " · porción",
            section,
            path);
        return true;
    }

    private static CompletionAnalysis? AnalyzeReceiver(
        DocumentSnapshot snapshot,
        ReceiverPath path,
        PrefixInfo prefix,
        RoutineScope scope,
        SectionInfo section,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<DelimiterFrame> delimiters,
        int braceDepth,
        int memberDotIndex)
    {
        string receiver = path.Base;
        bool dataDescriptor = IsDataDescriptorContext(
            section,
            scope,
            braceDepth,
            tokens,
            delimiters);
        bool routineDescriptor = IsRoutineDescriptorContext(section, scope);
        bool flowCall = IsFlowCallContext(scope, tokens, delimiters);

        if (path.Shape == ReceiverShape.Memory)
        {
            if (!scope.IsInBody)
            {
                return null;
            }

            ReceiverPath? memory = ResolveMemoryReceiver(snapshot, path, scope);
            return memory is null
                ? null
                : CompletionAnalysis.Member(
                    prefix,
                    scope,
                    string.Empty,
                    "Memory",
                    "Memoria",
                    section,
                    memory);
        }

        if (path.Shape == ReceiverShape.Port)
        {
            return scope.IsInBody
                ? CompletionAnalysis.Member(
                    prefix,
                    scope,
                    "port",
                    "port",
                    "Puerto",
                    section,
                    path)
                : null;
        }

        if (path.Shape == ReceiverShape.Pair)
        {
            // El par canónico de multiplicación/división es (gpr2;gpr0); la tupla
            // de efectos de flowLoop es (ipr; gpr1.decrement).
            return scope.IsInBody && (IsCanonicalPair(path) || IsFlowLoopPair(path))
                ? CompletionAnalysis.Member(
                    prefix,
                    scope,
                    path.Base,
                    "Pair",
                    IsFlowLoopPair(path) ? "Tupla · flowLoop" : "Par GPR",
                    section,
                    path)
                : null;
        }

        if (LanguageCatalog.Gprs.Any(gpr => string.Equals(gpr.Name, receiver, StringComparison.Ordinal)))
        {
            if (!scope.IsInBody)
            {
                return null;
            }

            bool isView = path.Members.Count == 1 &&
                IsValidGprView(receiver, path.Members[0]);
            if (path.Members.Count > 1 || (path.Members.Count == 1 && !isView))
            {
                return null;
            }

            return CompletionAnalysis.Member(
                prefix,
                scope,
                receiver,
                receiverKind: isView ? "GprView" : "Gpr",
                contextLabel: receiver,
                section,
                path);
        }

        if (path.Members.Count == 0)
        {
            switch (receiver)
            {
                case "port":
                    if (!scope.IsInBody)
                    {
                        return null;
                    }

                    // Tras `port.` el contexto decide: dentro de copy( se ofrecen
                    // los puertos del catálogo; dentro de outputIO(/inputIO( se
                    // continúa la cláusula 'address'; en nivel de sentencia se
                    // ofrecen los verbos de E/S por puertos.
                    int portOpener = FindEnclosingParen(tokens, delimiters, memberDotIndex);
                    string? portMethod = portOpener >= 0 ? GetMethodName(tokens, portOpener) : null;
                    return portMethod switch
                    {
                        "copy" => CompletionAnalysis.Member(
                            prefix, scope, "port", "PortNames", "Puerto · catálogo", section, path),
                        "outputIO" or "inputIO" => AnalyzePortIo(
                            tokens, portOpener, portMethod, prefix, scope, section),
                        _ => CompletionAnalysis.Member(
                            prefix, scope, "port", "PortVerbs", "Puerto · E/S por puertos", section, path),
                    };

                case "frf":
                    return scope.IsInBody
                        ? CompletionAnalysis.Member(prefix, scope, receiver, "frf", "frf", section, path)
                        : null;
                case "ipr":
                    return scope.IsInBody
                        ? CompletionAnalysis.Member(prefix, scope, receiver, "ipr", "ipr", section, path)
                        : null;
                case "Stack":
                    return scope.IsInBody
                        ? CompletionAnalysis.Member(prefix, scope, receiver, "Stack", "Stack", section, path)
                        : null;
                case "cpu":
                    return scope.IsInBody
                        ? CompletionAnalysis.Member(prefix, scope, receiver, "cpu", "cpu", section, path)
                        : null;
                case "dt" when section.Kind == SectionKind.Data &&
                    scope.Definition is null &&
                    braceDepth == 1:
                    return CompletionAnalysis.Member(prefix, scope, receiver, "Directive", ".data · dt", section, path);
                case "ex" when section.Kind == SectionKind.Execute &&
                    scope.Definition is null &&
                    braceDepth == 1:
                    return CompletionAnalysis.Member(prefix, scope, receiver, "Directive", ".execute · ex", section, path);
                case "rt" when section.Kind == SectionKind.Execute &&
                    scope.Definition is null &&
                    braceDepth == 2:
                    return CompletionAnalysis.Member(prefix, scope, receiver, "Directive", ".execute · rt", section, path);
                case "d" when dataDescriptor || routineDescriptor:
                    return CompletionAnalysis.Member(prefix, scope, receiver, "Directive", "Descriptor · d", section, path);
                case "c" when flowCall:
                    return CompletionAnalysis.Member(
                        prefix,
                        scope,
                        receiver,
                        "Directive",
                        "flowCall · c",
                        section,
                        path);
            }

            if (scope.IsInBody &&
                scope.Parameters.Any(parameter => string.Equals(parameter.Name, receiver, StringComparison.Ordinal)))
            {
                return CompletionAnalysis.Member(prefix, scope, receiver, "Register", receiver, section, path);
            }

            return null;
        }

        // Las cadenas fluidas conservan el orden canónico de sus miembros. El
        // receptor base sigue siendo `d` o `c`; los miembros indican qué
        // llamada se está escribiendo ahora y cuáles ya se consumieron.
        if (receiver == "d" && dataDescriptor)
        {
            return path.Members.SequenceEqual(new[] { "id" })
                ? CompletionAnalysis.Member(prefix, scope, "d.id", "Directive", "Descriptor · d", section, path)
                : null;
        }

        if (receiver == "d" && routineDescriptor)
        {
            if (path.Members.Count == 0)
            {
                return CompletionAnalysis.Member(
                    prefix,
                    scope,
                    receiver,
                    "Directive",
                    "Descriptor · d",
                    section,
                    path);
            }

            if (path.Members.SequenceEqual(new[] { "id" }) ||
                path.Members.SequenceEqual(new[] { "id", "returns" }))
            {
                return CompletionAnalysis.Member(
                    prefix,
                    scope,
                    "d." + string.Join(".", path.Members),
                    "Directive",
                    "Descriptor · d",
                    section,
                    path);
            }

            return null;
        }

        if (receiver == "c" && flowCall)
        {
            string? target = FindFlowTargetName(tokens, memberDotIndex);
            return CompletionAnalysis.Member(
                prefix,
                scope,
                "c." + string.Join(".", path.Members),
                "Directive",
                "flowCall · c",
                section,
                path,
                target);
        }

        return null;
    }

    private static ReceiverPath? ResolveMemoryReceiver(
        DocumentSnapshot snapshot,
        ReceiverPath path,
        RoutineScope scope)
    {
        string? addressBase = path.AddressBase;
        if (string.IsNullOrEmpty(addressBase))
        {
            return null;
        }

        bool isRegisterBase = IsRegisterBaseName(addressBase);
        bool isParameter = scope.Parameters.Any(parameter =>
            string.Equals(parameter.Name, addressBase, StringComparison.Ordinal));
        DataSymbol? data = CollectDataSymbols(snapshot).FirstOrDefault(symbol =>
            string.Equals(symbol.Name, addressBase, StringComparison.Ordinal));

        if (path.HasExplicitCapacity)
        {
            if (!isRegisterBase && !isParameter && data is null)
            {
                return null;
            }

            return path;
        }

        if (data is not null)
        {
            return path with { Bits = checked((int)data.BitSize) };
        }

        if (isParameter)
        {
            RoutineParameter parameter = scope.Parameters.First(candidate =>
                string.Equals(candidate.Name, addressBase, StringComparison.Ordinal));
            return path with { Bits = checked((int)parameter.Magnitude.Bits) };
        }

        // Un acceso por registro sin byte:N es rechazado por Core.
        return null;
    }

    private static bool IsRegisterBaseName(string name)
    {
        if (RegisterModel.TryGetGprIndex(name, out int index))
        {
            return index >= 0 && index < LanguageCatalog.Gprs.Count;
        }

        return false;
    }

    private static bool IsDataDescriptorContext(
        SectionInfo section,
        RoutineScope scope,
        int braceDepth,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<DelimiterFrame> delimiters) =>
        section.Kind == SectionKind.Data &&
        scope.Definition is null &&
        HasMethodCall(tokens, delimiters, "define", "dt");

    private static bool IsRoutineDescriptorContext(
        SectionInfo section,
        RoutineScope scope) =>
        section.Kind == SectionKind.Execute &&
        scope.Definition is not null &&
        !scope.IsInBody;

    private static bool IsFlowCallContext(
        RoutineScope scope,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<DelimiterFrame> delimiters) =>
        scope.Definition is not null &&
        scope.IsInBody &&
        HasMethodCall(tokens, delimiters, "flowCall", "ipr");

    private static bool HasMethodCall(
        IReadOnlyList<Token> tokens,
        IReadOnlyList<DelimiterFrame> delimiters,
        string method,
        string receiver)
    {
        foreach (DelimiterFrame frame in delimiters)
        {
            ReceiverPath? methodReceiver = GetMethodReceiver(tokens, frame.TokenIndex);
            if (frame.Kind != TokenKind.OpenParen ||
                !string.Equals(GetMethodName(tokens, frame.TokenIndex), method, StringComparison.Ordinal) ||
                !string.Equals(methodReceiver?.Base, receiver, StringComparison.Ordinal))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    private static bool IsValidGprView(string receiver, string slice)
    {
        GprDescriptor? descriptor = LanguageCatalog.Gprs.FirstOrDefault(
            gpr => string.Equals(gpr.Name, receiver, StringComparison.Ordinal));
        if (descriptor is null ||
            !TryParseSliceSuffix(slice, out RegisterView view, out _))
        {
            return false;
        }

        return descriptor.ValidViews.Any(candidate =>
            ViewOfSuffix(candidate.Suffix) == view);
    }

    private static bool TryParseSliceSuffix(
        string suffix,
        out RegisterView view,
        out int bits)
    {
        view = RegisterView.Invalid;
        bits = 0;
        if (!suffix.StartsWith(':'))
        {
            return false;
        }

        string range = suffix[1..];
        string? start = range;
        string? end = null;
        int dots = range.IndexOf("..", StringComparison.Ordinal);
        if (dots >= 0)
        {
            start = range[..dots];
            end = range[(dots + 2)..];
        }

        if (!RegisterModel.TryParseView(start, end, out view) ||
            view == RegisterView.Invalid)
        {
            view = RegisterView.Invalid;
            return false;
        }

        bits = view switch
        {
            RegisterView.Low32 => 32,
            RegisterView.Low16 => 16,
            RegisterView.Low8 or RegisterView.High8 => 8,
            _ => 64,
        };
        return true;
    }

    private static RegisterView ViewOfSuffix(string suffix)
    {
        if (suffix.Length == 0)
        {
            return RegisterView.Full;
        }

        return TryParseSliceSuffix(suffix, out RegisterView view, out _)
            ? view
            : RegisterView.Invalid;
    }

    private static bool IsFlagStateVerb(string method) =>
        FlagCatalog.TryGetFlags(method, out _) &&
        VerbCatalog.TryGet(method, out VerbDefinition definition) &&
        definition.Receivers.HasFlag(ReceiverShape.Frf) &&
        definition.MinArguments == 1 &&
        definition.MaxArguments == 1;

    private static CompletionAnalysis? AnalyzeMethod(
        DocumentSnapshot snapshot,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<DelimiterFrame> delimiters,
        int openerIndex,
        string method,
        PrefixInfo prefix,
        RoutineScope scope,
        SectionInfo section)
    {
        ReceiverPath receiverPath = GetMethodReceiver(tokens, openerIndex) ?? ReceiverPath.Empty;
        string receiver = receiverPath.Base;
        bool flowCall = IsFlowCallContext(scope, tokens, delimiters);
        bool dataDescriptor = IsDataDescriptorContext(
            section,
            scope,
            GetBraceDepth(tokens, prefix.EndOffset),
            tokens,
            delimiters);
        bool routineDescriptor = IsRoutineDescriptorContext(section, scope);

        switch (method)
        {
            case "test" when IsCanonicalTestTuple(tokens, openerIndex):
                return CompletionAnalysis.Argument(prefix, scope, "test", method, "frf · test");
            case "compare" when IsCanonicalCompareTuple(tokens, openerIndex):
                return CompletionAnalysis.Argument(prefix, scope, "compare", method, "frf · compare");
            case "add" when IsCanonicalAddTuple(tokens, openerIndex):
                return CompletionAnalysis.Argument(prefix, scope, "add", method, "dst · frf · add");
            case "target" when receiver == "c" && flowCall:
                return CompletionAnalysis.FlowTarget(prefix, scope, "flowCall · target");
            case "flowCall" when receiver == "ipr":
                return HasFlowContractStart(tokens, openerIndex, prefix.EndOffset)
                    ? CompletionAnalysis.FlowContract(prefix, scope, "ipr · flowCall · contrato")
                    : CompletionAnalysis.FlowCall(prefix, scope, "ipr · flowCall");
            case "flowJump" when receiver == "ipr":
                return CompletionAnalysis.FlowTargetLabel(prefix, scope, "ipr · flowJump");
            // flowLoop solo es válido sobre la tupla de efectos (ipr; gpr1.decrement);
            // la forma antigua ipr.flowLoop(@etiqueta) se rechaza con FASM4001.
            case "flowLoop" when receiver == "ipr" && IsFlowLoopPair(receiverPath):
                return CompletionAnalysis.Argument(
                    prefix,
                    scope,
                    receiver,
                    method,
                    "ipr · flowLoop");
            case "inputs" when receiver == "c" && flowCall:
                return CompletionAnalysis.FlowInputs(
                    prefix,
                    scope,
                    "flowCall · inputs",
                    FindFlowTargetName(tokens, openerIndex));
            case "output" when receiver == "c" && flowCall:
                return CompletionAnalysis.FlowOutput(
                    prefix,
                    scope,
                    "flowCall · output",
                    FindFlowTargetName(tokens, openerIndex));
            case "returns" when receiver == "d" && routineDescriptor:
                return CompletionAnalysis.Argument(
                    prefix,
                    scope,
                    receiver,
                    method,
                    "Contrato · returns");
            case "id" when receiver == "d" && (dataDescriptor || routineDescriptor):
                return CompletionAnalysis.Argument(
                    prefix,
                    scope,
                    receiver,
                    method,
                    routineDescriptor ? "Rutina · id" : "Dato · id");
            case "value" when receiver == "d" && dataDescriptor:
                return CompletionAnalysis.Argument(
                    prefix,
                    scope,
                    receiver,
                    method,
                    ".data · value");
            case "define" when receiver is "dt" or "rt":
                return CompletionAnalysis.Argument(
                    prefix,
                    scope,
                    receiver,
                    method,
                    "Directiva · define");
            case "routines" when receiver == "ex":
                return CompletionAnalysis.Argument(
                    prefix,
                    scope,
                    receiver,
                    method,
                    "Directiva · routines");
            case "run" when receiver == "d" && routineDescriptor:
                return CompletionAnalysis.Argument(
                    prefix,
                    scope,
                    receiver,
                    method,
                    "Rutina · cuerpo");
            case "outputIO" or "inputIO" when receiver == "port":
                return AnalyzePortIo(tokens, openerIndex, method, prefix, scope, section);
        }

        if (VerbCatalog.TryGet(method, out VerbDefinition definition) &&
            TryGetReceiverShape(receiverPath, scope, out ReceiverShape receiverShape) &&
            definition.Receivers.HasFlag(receiverShape) &&
            (!definition.Receivers.HasFlag(ReceiverShape.Pair) ||
                IsPairVerbAllowed(receiverPath, method)))
        {
            string context = method switch
            {
                "copy" => "Operando · copy",
                "loadAddress" => "Dirección · loadAddress",
                _ when receiver == "Stack" => "Pila · " + method,
                _ when receiver == "frf" => "Bandera · " + method,
                _ when receiver == "ipr" => "ipr · " + method,
                _ when receiver == "cpu" => "cpu · " + method,
                _ => "Argumento · " + method,
            };
            return CompletionAnalysis.Argument(
                prefix,
                scope,
                receiver,
                method,
                context,
                receiverPath);
        }

        return CompletionAnalysis.None;
    }

    private static IReadOnlyList<Candidate> CreateCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        return analysis.Kind switch
        {
            CompletionKind.Root => CreateRootCandidates(analysis),
            CompletionKind.Data => CreateDataCandidates(analysis),
            CompletionKind.Execute => CreateExecuteCandidates(analysis),
            CompletionKind.RoutinesBlock => CreateRoutinesBlockCandidates(analysis),
            CompletionKind.RoutineDescriptor => CreateRoutineDescriptorCandidates(analysis),
            CompletionKind.RoutineBody => CreateRoutineBodyCandidates(snapshot, analysis),
            CompletionKind.Member => CreateMemberCandidates(snapshot, analysis),
            CompletionKind.Label => CreateLabelCandidates(analysis),
            CompletionKind.Memory => CreateMemoryCandidates(snapshot, analysis),
            CompletionKind.PortAddress => CreatePortAddressCandidates(),
            CompletionKind.Magnitude => CreateMagnitudeCandidates(analysis.MagnitudeKind),
            CompletionKind.FlowCall => CreateFlowCallCandidates(snapshot, analysis),
            CompletionKind.FlowContract => CreateFlowContractCandidates(snapshot, analysis),
            CompletionKind.FlowTarget => CreateFlowTargetCandidates(snapshot, analysis),
            CompletionKind.FlowTargetLabel => CreateFlowAddressCandidates(analysis),
            CompletionKind.FlowInputs => CreateFlowInputCandidates(snapshot, analysis),
            CompletionKind.FlowOutput => CreateFlowOutputCandidates(snapshot, analysis),
            CompletionKind.Argument => CreateArgumentCandidates(snapshot, analysis),
            CompletionKind.PortIo => CreatePortIoCandidates(analysis),
            _ => Array.Empty<Candidate>(),
        };
    }

    private static IReadOnlyList<Candidate> CreateRootCandidates(CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        foreach (FlowConstructorDescriptor constructor in LanguageCatalog.FlowConstructors)
        {
            bool allowed = analysis.Section.Kind switch
            {
                SectionKind.None => constructor.Name is ".data" or ".execute",
                SectionKind.Data => constructor.Name == ".execute",
                SectionKind.Execute => constructor.Name == ".initialize",
                _ => false,
            };

            if (!allowed || !LspCatalog.TryGetItem(constructor.Name, out LspCompletionItem source))
            {
                continue;
            }

            string insertion = analysis.HasLeadingDot
                ? constructor.Name.TrimStart('.')
                : constructor.Name;
            string filter = constructor.Name.TrimStart('.');
            candidates.Add(FromCatalog(
                source,
                constructor.Name,
                insertion,
                filter,
                "Flujo",
                "00_" + filter,
                source.Metadata?.Category ?? "Flujo"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateDataCandidates(CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        AddSectionReceiver(
            candidates,
            "dt",
            ".data(dt -> { ... })",
            "Receptor de la sección .data.",
            "Parámetro de la lambda de .data: el bloque declara símbolos con dt.define<byte:N>(d -> d.id(nombre).value(valor)).",
            "01_dt");
        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateExecuteCandidates(CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        AddSectionReceiver(
            candidates,
            "ex",
            ".execute(ex -> { ... })",
            "Receptor de la sección .execute.",
            "Parámetro de la lambda de .execute: el bloque agrupa rutinas con ex.routines(rt -> { ... }).",
            "01_ex");
        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateRoutinesBlockCandidates(CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        AddSectionReceiver(
            candidates,
            "rt",
            "ex.routines(rt -> { ... })",
            "Receptor del bloque de rutinas.",
            "Parámetro de la lambda de ex.routines: el bloque define rutinas con rt.define(d -> { ... }).",
            "01_rt");
        return candidates;
    }

    /// <summary>
    /// Ofrece el receptor de una sección como variable con inserción igual a su
    /// nombre. La sentencia completa se alcanza tras el punto: <c>dt.</c> ofrece
    /// <c>define</c>, <c>ex.</c> ofrece <c>routines</c>, etc.
    /// </summary>
    private static void AddSectionReceiver(
        ICollection<Candidate> candidates,
        string name,
        string signature,
        string detail,
        string documentation,
        string sortText)
    {
        var metadata = new FluentItemMetadata(
            Category: "Contexto",
            Signature: signature,
            Description: detail,
            Inputs: "Ninguno",
            Modifies: "Estructura del programa",
            Returns: "Sección configurada");

        candidates.Add(new Candidate(
            name,
            CompletionItemKind.Variable,
            detail,
            MarkupContent.Markdown(documentation),
            name,
            name,
            "Contexto",
            sortText,
            metadata));
    }

    private static IReadOnlyList<Candidate> CreateRoutineDescriptorCandidates(CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        AddDirectiveStatement(candidates, "d.id", "id", "d", "01_id");
        AddDirectiveStatement(candidates, "d.returns", "returns", "d", "02_returns");
        AddDirectiveStatement(candidates, "d.run", "run", "d", "03_run");
        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateRoutineBodyCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            if (LspCatalog.TryGetItem(gpr.Name, out LspCompletionItem source))
            {
                candidates.Add(FromCatalog(
                    source,
                    gpr.Name,
                    gpr.Name,
                    gpr.Name,
                    "Registros",
                    "01_" + gpr.Name,
                    source.Metadata?.Category ?? "Registros"));
            }
        }

        foreach (UnitDescriptor unit in LanguageCatalog.Units)
        {
            if (unit.Unit is RegisterUnit.None)
            {
                // port es un operando de hardware, no un receptor identificable
                // por nombre dentro del cuerpo de una rutina.
                continue;
            }

            if (LspCatalog.TryGetItem(unit.Name, out LspCompletionItem source))
            {
                candidates.Add(FromCatalog(
                    source,
                    unit.Name,
                    unit.Name,
                    unit.Name,
                    "Registros",
                    "02_" + unit.Name,
                    source.Metadata?.Category ?? "Registros"));
            }
        }

        foreach (RoutineParameter parameter in analysis.Scope.Parameters)
        {
            candidates.Add(CreateParameterCandidate(parameter));
        }

        candidates.AddRange(CreateStatementSnippets(snapshot, analysis.Prefix.EndOffset));

        return candidates
            .GroupBy(candidate => candidate.Label, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
    }

    /// <summary>
    /// Snippets canónicos para instrucciones complejas, adaptados al contexto
    /// conocido del documento (etiquetas, rutinas y GPR cargados).
    /// </summary>
    private static IReadOnlyList<Candidate> CreateStatementSnippets(
        DocumentSnapshot snapshot,
        int offset)
    {
        var candidates = new List<Candidate>();
        IReadOnlyList<string> loaded = CollectLoadedGprs(snapshot, offset);
        string firstByte = PickLoaded(loaded, "gpr0:8", ":8");
        string firstFull = PickLoaded(loaded, "gpr0", fullOnly: true);

        string flowLoop = LanguageCatalog.SnippetsByKey["flowLoop"].Template;
        string? label = CollectLocalLabelsBefore(snapshot, offset).LastOrDefault();
        if (label is not null)
        {
            flowLoop = flowLoop.Replace("${1:etiqueta}", "${1:" + label + "}", StringComparison.Ordinal);
        }

        AddSnippet(candidates, "flowLoop", "flowLoop", flowLoop, "flowLoop");

        string testSelf = LanguageCatalog.SnippetsByKey["testSelf"].Template
            .Replace("${1:gpr0}", "${1:" + firstByte + "}", StringComparison.Ordinal);
        string testMask = LanguageCatalog.SnippetsByKey["testMask"].Template
            .Replace("${1:gpr0:8}", "${1:" + firstByte + "}", StringComparison.Ordinal);
        AddSnippet(candidates, "testSelf", "testSelf", testSelf, "testSelf");
        AddSnippet(candidates, "testMask", "testMask", testMask, "testMask");

        // compare (Decisión 0046): rellena op1/op2 con dos GPR cargados de 64
        // bits distintos; si el contexto no ofrece dos, conserva el predeterminado.
        string compareFirst = PickLoaded(loaded, "gpr1", fullOnly: true);
        string compareSecond = PickLoaded(
            loaded.Where(candidate => !string.Equals(candidate, compareFirst, StringComparison.Ordinal)).ToList(),
            "gpr2",
            fullOnly: true);
        string compare = LanguageCatalog.SnippetsByKey["compare"].Template
            .Replace("${1:gpr1}", "${1:" + compareFirst + "}", StringComparison.Ordinal)
            .Replace("${2:gpr2}", "${2:" + compareSecond + "}", StringComparison.Ordinal);
        AddSnippet(candidates, "compare", "compare", compare, "compare");

        // add (Decisión 0047): ADD y ADC rellenan dst/op1 y op2 con GPR
        // cargados del mismo ancho cuando el contexto los ofrece.
        string addFirst = PickLoaded(loaded, "gpr0", fullOnly: true);
        string addSecond = PickLoaded(
            loaded.Where(candidate => !string.Equals(candidate, addFirst, StringComparison.Ordinal)).ToList(),
            "gpr1",
            fullOnly: true);
        string add = LanguageCatalog.SnippetsByKey["add"].Template
            .Replace("${1:gpr0}", "${1:" + addFirst + "}", StringComparison.Ordinal)
            .Replace("${2:gpr1}", "${2:" + addSecond + "}", StringComparison.Ordinal);
        string addAdc = LanguageCatalog.SnippetsByKey["addWithCarry"].Template
            .Replace("${1:gpr2}", "${1:" + addFirst + "}", StringComparison.Ordinal)
            .Replace("${2:gpr3}", "${2:" + addSecond + "}", StringComparison.Ordinal);
        AddSnippet(candidates, "add", "add", add, "add");
        AddSnippet(candidates, "addWithCarry", "addWithCarry", addAdc, "addWithCarry");

        foreach (LocalRoutine routine in CollectRoutines(snapshot))
        {
            string contract = "c.target(" + routine.Name + ")";
            var inputs = new List<string>(routine.Parameters.Count);
            foreach (LocalRoutineParameter parameter in routine.Parameters)
            {
                string? input = GetExpectedInputDisplay(parameter);
                if (input is null)
                {
                    inputs.Clear();
                    break;
                }

                inputs.Add(input);
            }

            if (inputs.Count == routine.Parameters.Count && inputs.Count > 0)
            {
                contract += ".inputs(" + string.Join(", ", inputs) + ")";
            }

            if (routine.ReturnDisplay is { } output)
            {
                contract += ".output(" + output + ")";
            }

            AddSnippet(
                candidates,
                "flowCall",
                "ipr.flowCall(" + routine.Name + ")",
                "ipr.flowCall(c -> " + contract + "$0)",
                "flowCall");
        }

        string bitExtract = LanguageCatalog.SnippetsByKey["bitExtract"].Template
            .Replace("${1:gpr0}", "${1:" + firstFull + "}", StringComparison.Ordinal)
            .Replace("${3:gpr0}", "${3:" + firstFull + "}", StringComparison.Ordinal);
        if (!string.Equals(firstFull, "gpr0", StringComparison.Ordinal))
        {
            bitExtract = bitExtract.Replace("${4:gpr9}", "${4:" + firstFull + "}", StringComparison.Ordinal);
        }
        AddSnippet(candidates, "bitExtract", "bitExtract", bitExtract, "bitExtract");

        AddSnippet(
            candidates,
            "outputIO",
            "port.outputIO",
            LanguageCatalog.SnippetsByKey["outputIO"].Template,
            "port.outputIO");
        AddSnippet(
            candidates,
            "inputIO",
            "port.inputIO",
            LanguageCatalog.SnippetsByKey["inputIO"].Template,
            "port.inputIO");

        return candidates;
    }

    private static void AddSnippet(
        List<Candidate> candidates,
        string key,
        string label,
        string template,
        string filterText,
        string? detailOverride = null)
    {
        string verb = key switch
        {
            "testSelf" or "testMask" => "test",
            "flowCall" => "flowCall",
            "bitExtract" => "bitExtract",
            "outputIO" => "outputIO",
            "inputIO" => "inputIO",
            _ => key,
        };

        SnippetDescriptor descriptor = LanguageCatalog.SnippetsByKey[key];
        string? detail = detailOverride ?? descriptor.Description;
        FluentItemMetadata? metadata = null;
        if (!string.IsNullOrEmpty(verb) && LspCatalog.TryGetItem(verb + "($0)", out LspCompletionItem source))
        {
            metadata = source.Metadata;
            detail ??= source.Detail;
        }

        candidates.Add(new Candidate(
            label,
            CompletionItemKind.Snippet,
            detail,
            MarkupContent.Markdown(descriptor.Description),
            template,
            filterText,
            "Snippet",
            "00_" + key,
            metadata ?? new FluentItemMetadata(
                Category: "Snippets",
                Signature: template,
                Description: descriptor.Description,
                Inputs: "Según contexto",
                Modifies: "Según instrucción",
                Returns: string.Empty)));
    }

    private static IReadOnlyList<string> CollectLoadedGprs(DocumentSnapshot snapshot, int offset)
    {
        var loaded = new List<string>();
        var seen = new HashSet<int>();
        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (StatementSyntax statement in routine.Body)
            {
                if (statement.Span.Start >= offset)
                {
                    continue;
                }

                if (statement is not ActionStatementSyntax action
                    || action.Verb.Text is "test" or "compare" or "flowCall" or "flowJump")
                {
                    continue;
                }

                if (RegisterModel.TryResolve(action.Receiver, out RegisterReference reference)
                    && reference.IsGpr
                    && reference.View != RegisterView.Invalid
                    && seen.Add(reference.Index))
                {
                    loaded.Add(reference.Display);
                }
            }
        }

        return loaded;
    }

    private static string PickLoaded(
        IReadOnlyList<string> loaded,
        string fallback,
        string? suffix = null,
        bool fullOnly = false)
    {
        foreach (string candidate in loaded)
        {
            bool matches = fullOnly
                ? !candidate.Contains(':', StringComparison.Ordinal)
                : suffix is not null && candidate.EndsWith(suffix, StringComparison.Ordinal);
            if (matches)
            {
                return candidate;
            }
        }

        return fallback;
    }

    private static IReadOnlyList<string> CollectLocalLabelsBefore(DocumentSnapshot snapshot, int offset)
    {
        var labels = new List<string>();
        foreach (RoutineDefinitionSyntax routine in snapshot.ParseResult.Root.Execute?.Routines ?? [])
        {
            foreach (StatementSyntax statement in routine.Body)
            {
                if (statement is LabelStatementSyntax label && label.Span.Start < offset)
                {
                    labels.Add(label.Label.Text.TrimStart('@'));
                }
            }
        }

        return labels;
    }

    private static IReadOnlyList<Candidate> CreateMemberCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        return analysis.ReceiverKind switch
        {
            "Gpr" or "GprView" => CreateGprCandidates(analysis),
            "GprSlice" => CreateGprSliceCandidates(analysis),
            "Register" => CreateVerbCandidates(ReceiverShape.Register),
            "Memory" => CreateMemoryMemberCandidates(analysis),
            "port" => CreateVerbCandidates(ReceiverShape.Port),
            "PortNames" => CreatePortNameCandidates(),
            "PortVerbs" => CreatePortIoVerbCandidates(),
            "Pair" => CreatePairCandidates(analysis),
            "frf" => CreateFrfCandidates(),
            "ipr" => CreateIprCandidates(),
            "Stack" => CreateStackCandidates(),
            "cpu" => CreateCpuCandidates(),
            "Directive" => CreateDirectiveMemberCandidates(snapshot, analysis),
            _ => Array.Empty<Candidate>(),
        };
    }

    private static IReadOnlyList<Candidate> CreateGprCandidates(
        CompletionAnalysis analysis)
    {
        int receiverBits = TryGetReceiverBits(analysis) ?? 64;
        return CreateVerbCandidates(
            ReceiverShape.Register,
            definition => receiverBits > 8 ||
                definition.Name != "copyUnsigned");
    }

    private static IReadOnlyList<Candidate> CreateGprSliceCandidates(
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        GprDescriptor? descriptor = LanguageCatalog.Gprs.FirstOrDefault(
            gpr => string.Equals(gpr.Name, analysis.Receiver, StringComparison.Ordinal));
        if (descriptor is null)
        {
            return candidates;
        }

        foreach (RegisterViewDescriptor view in descriptor.ValidViews)
        {
            string suffix = view.Suffix.Length == 0 ? ":64" : view.Suffix;
            string label = descriptor.Name + suffix;
            if (!LspCatalog.TryGetItem(label, out LspCompletionItem source))
            {
                continue;
            }

            string insertion = suffix[1..];
            candidates.Add(FromCatalog(
                source,
                label,
                insertion,
                insertion,
                "Registros",
                GetSliceSortText(suffix) + "_" + label,
                source.Metadata?.Category ?? "Registros"));
        }

        return candidates;
    }

    private static string GetSliceSortText(string suffix) => suffix switch
    {
        ":8" => "01",
        ":16" => "02",
        ":32" => "03",
        ":8..15" => "04",
        ":64" => "05",
        _ => "06",
    };

    private static IReadOnlyList<Candidate> CreateMemoryMemberCandidates(
        CompletionAnalysis analysis)
    {
        return CreateVerbCandidates(
            ReceiverShape.Memory,
            definition => analysis.ReceiverPath.HasExplicitCapacity ||
                definition.Name is not ("copyBlock" or "fillBlock"));
    }

    private static IReadOnlyList<Candidate> CreatePairCandidates(
        CompletionAnalysis analysis)
    {
        ReceiverPath path = analysis.ReceiverPath;
        bool canonical = IsCanonicalPair(path);
        bool flowLoop = IsFlowLoopPair(path);
        if (!canonical && !flowLoop)
        {
            return Array.Empty<Candidate>();
        }

        // (gpr2;gpr0) admite multiply/divide; la tupla (ipr; gpr1.decrement)
        // admite únicamente flowLoop.
        return CreateVerbCandidates(
            ReceiverShape.Pair,
            definition => flowLoop
                ? definition.Name == "flowLoop"
                : definition.Name is "multiply" or "divide");
    }

    private static IReadOnlyList<Candidate> CreateFrfCandidates()
    {
        var candidates = new List<Candidate>();
        var physicalNames = LanguageCatalog.Flags.Select(flag => flag.Name).ToHashSet(StringComparer.Ordinal);

        foreach (FlagDescriptor flag in LanguageCatalog.Flags)
        {
            string label = "frf." + flag.Name;
            if (!LspCatalog.TryGetItem(label, out LspCompletionItem source))
            {
                continue;
            }

            candidates.Add(FromCatalog(
                source,
                label,
                flag.Name,
                flag.Name,
                "Registros",
                "00_" + flag.Name,
                source.Metadata?.Category ?? "Registros"));
        }

        foreach (FlagAliasDescriptor alias in LanguageCatalog.FlagAliases)
        {
            if (physicalNames.Contains(alias.Alias))
            {
                continue;
            }

            string label = "frf." + alias.Alias;
            if (!LspCatalog.TryGetItem(label, out LspCompletionItem source))
            {
                continue;
            }

            candidates.Add(FromCatalog(
                source,
                label,
                alias.Alias,
                alias.Alias,
                "Registros",
                "01_" + alias.Alias,
                source.Metadata?.Category ?? "Registros"));
        }

        candidates.AddRange(CreateVerbCandidates(ReceiverShape.Frf));
        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateIprCandidates()
    {
        var candidates = new List<Candidate>();
        if (LspCatalog.TryGetItem("ipr.current", out LspCompletionItem current))
        {
            candidates.Add(FromCatalog(
                current,
                "ipr.current",
                "current",
                "current",
                "Registros",
                "00_current",
                current.Metadata?.Category ?? "Registros"));
        }

        candidates.AddRange(CreateVerbCandidates(ReceiverShape.Ipr));
        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateStackCandidates() =>
        CreateVerbCandidates(ReceiverShape.Stack);

    private static IReadOnlyList<Candidate> CreateCpuCandidates() =>
        CreateVerbCandidates(ReceiverShape.Cpu);

    private static IReadOnlyList<Candidate> CreateVerbCandidates(
        ReceiverShape receiverShape,
        Func<VerbDefinition, bool>? predicate = null)
    {
        var candidates = new List<Candidate>();
        foreach (VerbDescriptor verb in LanguageCatalog.Verbs)
        {
            if (!VerbCatalog.TryGet(verb.Name, out VerbDefinition definition) ||
                !definition.Receivers.HasFlag(receiverShape) ||
                (predicate is not null && !predicate(definition)))
            {
                continue;
            }

            string sourceLabel = verb.Name + "($0)";
            if (!LspCatalog.TryGetItem(sourceLabel, out LspCompletionItem source))
            {
                continue;
            }

            bool noArguments = verb.MinArguments == 0 && verb.MaxArguments == 0;
            string insertion = noArguments ? verb.Name + "()" : verb.Name + "($0)";
            candidates.Add(FromCatalog(
                source,
                verb.Name,
                insertion,
                verb.Name,
                "Verbos",
                (receiverShape == ReceiverShape.Register ? "10_" : "01_") + verb.Name,
                source.Metadata?.Category ?? "Verbos"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateDirectiveMemberCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        IReadOnlyList<string> members = analysis.ReceiverPath.Members;

        // Tras el punto la etiqueta es el nombre del miembro (define, id, value,
        // returns, run, target, inputs, output); la inserción ya lo era.
        switch (analysis.ReceiverPath.Base)
        {
            case "dt" when members.Count == 0:
                AddContextDirective(
                    candidates,
                    "define",
                    "define",
                    "01_define",
                    "dt.define<byte:N>(d -> d.id(nombre).value(valor))",
                    "Declara un símbolo de datos en .data.",
                    "La capacidad byte:N reserva N bytes para el símbolo y admite múltiplos binarios (kiloByte…). "
                    + "El valor se declara con d.value(...) y se lee con símbolo.value; la capacidad con "
                    + "símbolo.value.length y la dirección con símbolo.address.");
                break;
            case "ex" when members.Count == 0:
                AddDirective(candidates, "routines", "routines", "routines", "01_routines");
                break;
            case "rt" when members.Count == 0:
                AddContextDirective(
                    candidates,
                    "define",
                    "define",
                    "01_define",
                    "rt.define(d -> { d.id(nombre).returns(gpr0).run(() -> { ... }) })",
                    "Declara una rutina ejecutable.",
                    "d.id fija el identificador, d.returns declara el registro de retorno y d.run recibe el "
                    + "cuerpo; los parámetros de entrada se tipan con byte:N (arg1<byte:N>… en gpr1, gpr2, "
                    + "gpr8 y gpr9).");
                break;
            case "d" when analysis.Section.Kind == SectionKind.Data && members.Count == 0:
                AddDirective(candidates, "id", "id", "id", "01_id");
                break;
            case "d" when analysis.Section.Kind == SectionKind.Data &&
                members.SequenceEqual(new[] { "id" }):
                AddDirective(candidates, "value", "value", "value", "01_value");
                break;
            case "d" when analysis.Section.Kind != SectionKind.Data && members.Count == 0:
                AddDirective(candidates, "id", "id", "id", "01_id");
                AddDirective(candidates, "returns", "returns", "returns", "02_returns");
                AddDirective(candidates, "run", "run", "run", "03_run");
                break;
            case "d" when analysis.Section.Kind != SectionKind.Data &&
                members.SequenceEqual(new[] { "id" }):
                AddDirective(candidates, "returns", "returns", "returns", "01_returns");
                AddDirective(candidates, "run", "run", "run", "02_run");
                break;
            case "d" when analysis.Section.Kind != SectionKind.Data &&
                members.SequenceEqual(new[] { "id", "returns" }):
                AddDirective(candidates, "run", "run", "run", "01_run");
                break;
            case "c" when members.Count == 0:
                AddDirective(candidates, "target", "target", "target", "01_target");
                break;
            case "c" when members.SequenceEqual(new[] { "target" }):
                AddFlowContractMembers(candidates, snapshot, analysis.TargetName);
                break;
            case "c" when members.SequenceEqual(new[] { "target", "inputs" }):
                LocalRoutine? target = FindLocalRoutine(snapshot, analysis.TargetName);
                if (target?.HasReturn == true)
                {
                    AddDirective(candidates, "output", "output", "output", "01_output");
                }
                break;
        }

        return candidates;
    }

    /// <summary>
    /// Ofrece una directiva con firma, detalle y documentación propios del
    /// contexto (.data o .execute): una única firma según la sección, una frase
    /// de detalle, documentación que explica la Unidad/Tamaño sin repetir la
    /// descripción y sin Markdown (la tarjeta del IDE la pinta como texto
    /// plano).
    /// </summary>
    private static void AddContextDirective(
        ICollection<Candidate> candidates,
        string directiveName,
        string filter,
        string sortText,
        string signature,
        string detail,
        string documentation)
    {
        if (!LspCatalog.TryGetItem(directiveName, out LspCompletionItem source))
        {
            return;
        }

        var metadata = new FluentItemMetadata(
            Category: "Directivas",
            Signature: signature,
            Description: detail,
            Inputs: "Según sintaxis",
            Modifies: "Estructura del programa",
            Returns: "Símbolo configurado");

        candidates.Add(new Candidate(
            directiveName,
            source.Kind,
            detail,
            MarkupContent.Markdown(documentation),
            directiveName,
            filter,
            "Directivas",
            sortText,
            metadata));
    }

    private static void AddFlowContractMembers(
        ICollection<Candidate> candidates,
        DocumentSnapshot snapshot,
        string targetName)
    {
        LocalRoutine? target = FindLocalRoutine(snapshot, targetName);
        if (target is null)
        {
            return;
        }

        if (target.ParameterCount > 0)
        {
            // Core exige declarar `.inputs(...)` antes de `.output(...)` cuando
            // la rutina recibe parámetros. No se ofrece una salida prematura
            // que produciría un contrato incompleto.
            AddDirective(candidates, "inputs", "inputs", "inputs", "01_inputs");
            return;
        }

        if (target.HasReturn)
        {
            AddDirective(candidates, "output", "output", "output", "01_output");
        }
    }

    private static LocalRoutine? FindLocalRoutine(
        DocumentSnapshot snapshot,
        string name) =>
        string.IsNullOrEmpty(name)
            ? null
            : CollectRoutines(snapshot).FirstOrDefault(
                routine => string.Equals(routine.Name, name, StringComparison.Ordinal));

    private static IReadOnlyList<Candidate> CreateLabelCandidates(CompletionAnalysis analysis)
    {
        if (analysis.IsLabelDeclaration)
        {
            // En una declaración no se propone una etiqueta ya existente. Los
            // nombres nuevos se escriben libremente; el catálogo solo contiene
            // referencias a etiquetas ya declaradas.
            return Array.Empty<Candidate>();
        }

        var candidates = new List<Candidate>();
        foreach (LocalLabel label in analysis.Scope.Labels)
        {
            if (label.StartOffset == analysis.Prefix.StartOffset)
            {
                // No se ofrece como destino la misma etiqueta que el usuario
                // está declarando en la posición actual.
                continue;
            }

            candidates.Add(new Candidate(
                label.Name,
                CompletionItemKind.Reference,
                "Etiqueta local: " + label.Name,
                MarkupContent.Markdown("Etiqueta local `" + label.Name + "` definida en la rutina actual."),
                label.Name,
                label.Name,
                "Etiquetas",
                "00_" + label.Name,
                new FluentItemMetadata(
                    Category: "Etiquetas",
                    Signature: label.Name + ":",
                    Description: "Punto de anclaje de flujo local.",
                    Inputs: "Ninguno",
                    Modifies: "ipr",
                    Returns: "Destino de salto")));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateFlowAddressCandidates(
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>(CreateLabelCandidates(analysis));
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            if (!LspCatalog.TryGetItem(gpr.Name, out LspCompletionItem source))
            {
                continue;
            }

            candidates.Add(FromCatalog(
                source,
                gpr.Name,
                gpr.Name,
                gpr.Name,
                "Registros",
                "01_" + gpr.Name,
                source.Metadata?.Category ?? "Registros"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateMemoryCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        foreach (DataSymbol data in CollectDataSymbols(snapshot))
        {
            candidates.Add(CreateDataCandidate(data));
        }

        if (analysis.HasExplicitCapacity)
        {
            foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
            {
                if (LspCatalog.TryGetItem(gpr.Name, out LspCompletionItem source))
                {
                    candidates.Add(FromCatalog(
                        source,
                        gpr.Name,
                        gpr.Name,
                        gpr.Name,
                        "Registros",
                        "01_" + gpr.Name,
                        source.Metadata?.Category ?? "Registros"));
                }
            }
        }

        foreach (RoutineParameter parameter in analysis.Scope.Parameters)
        {
            candidates.Add(CreateParameterCandidate(parameter));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreatePortAddressCandidates()
    {
        if (!LspCatalog.TryGetItem("gpr2:16", out LspCompletionItem source))
        {
            return Array.Empty<Candidate>();
        }

        return new[]
        {
            FromCatalog(
                source,
                "gpr2:16",
                "gpr2:16",
                "gpr2:16",
                "Registros",
                "00_gpr2:16",
                source.Metadata?.Category ?? "Registros"),
        };
    }

    // ────────────────── E/S por puertos (port.outputIO/inputIO) ──────────────────

    /// <summary>
    /// Analiza el contexto dentro de <c>port.outputIO(...)</c> o
    /// <c>port.inputIO(...)</c>: la cláusula en la que está el cursor decide
    /// entre la palabra clave <c>address</c>, la dirección (<c>gpr2:16</c> o
    /// puertos de 1 byte), la cláusula de dato (<c>value</c>/<c>into</c>) y el
    /// acumulador (<c>gpr0:8/16/32</c>).
    /// </summary>
    private static CompletionAnalysis? AnalyzePortIo(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        string method,
        PrefixInfo prefix,
        RoutineScope scope,
        SectionInfo section)
    {
        if (!scope.IsInBody)
        {
            return null;
        }

        PortIoClause clause = ClassifyPortIoClause(tokens, openerIndex, prefix);
        return CompletionAnalysis.PortIo(
            prefix,
            scope,
            section,
            method,
            clause,
            openerIndex,
            $"Puerto · {method} · {GetPortIoClauseLabel(clause)}");
    }

    private static string GetPortIoClauseLabel(PortIoClause clause) => clause switch
    {
        PortIoClause.AddressKeyword => "address",
        PortIoClause.AddressOperand => "dirección",
        PortIoClause.DataClause => "cláusula de dato",
        PortIoClause.DataOperand => "acumulador",
        _ => "sentencia completa",
    };

    /// <summary>
    /// Clasifica la cláusula de <c>port.outputIO</c>/<c>port.inputIO</c> a partir
    /// de los tokens completados antes del prefijo del cursor.
    /// </summary>
    private static PortIoClause ClassifyPortIoClause(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        PrefixInfo prefix)
    {
        int boundary = prefix.StartOffset;
        int addressIndex = -1;
        int dataClauseIndex = -1;

        for (int index = openerIndex + 1; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Span.End > boundary || token.Kind == TokenKind.CloseParen)
            {
                break;
            }

            if (!IsIdentifierToken(token.Kind))
            {
                continue;
            }

            if (addressIndex < 0 && token.Text == "address")
            {
                addressIndex = index;
            }
            else if (addressIndex >= 0 && dataClauseIndex < 0 && token.Text is "value" or "into")
            {
                dataClauseIndex = index;
            }
        }

        if (addressIndex < 0)
        {
            return PortIoClause.AddressKeyword;
        }

        if (dataClauseIndex >= 0)
        {
            bool hasDataOperand = false;
            for (int index = dataClauseIndex + 1; index < tokens.Count; index++)
            {
                Token token = tokens[index];
                if (token.Span.End > boundary || token.Kind == TokenKind.CloseParen)
                {
                    break;
                }

                hasDataOperand = true;
            }

            return hasDataOperand ? PortIoClause.Done : PortIoClause.DataOperand;
        }

        int last = LastCompletedTokenIndex(tokens, boundary);
        if (last == addressIndex)
        {
            return PortIoClause.AddressOperand;
        }

        if (last > addressIndex)
        {
            Token token = tokens[last];
            bool dotAfterPort = token.Kind == TokenKind.Dot
                && last > 0
                && tokens[last - 1].Kind == TokenKind.Port;
            bool colonAfterGpr = token.Kind == TokenKind.Colon
                && last > 0
                && IsIdentifierToken(tokens[last - 1].Kind)
                && RegisterModel.TryGetGprIndex(tokens[last - 1].Text, out _);

            if (token.Kind == TokenKind.Port || dotAfterPort || colonAfterGpr)
            {
                return PortIoClause.AddressOperand;
            }
        }

        return PortIoClause.DataClause;
    }

    /// <summary>Índice del último token completo (Span.End ≤ límite) o -1.</summary>
    private static int LastCompletedTokenIndex(IReadOnlyList<Token> tokens, int boundary)
    {
        int last = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Kind == TokenKind.EndOfFile || token.Span.End > boundary)
            {
                break;
            }

            last = index;
        }

        return last;
    }

    /// <summary>Paréntesis abierto más interno que contiene el índice indicado.</summary>
    private static int FindEnclosingParen(
        IReadOnlyList<Token> tokens,
        IReadOnlyList<DelimiterFrame> delimiters,
        int beforeIndex)
    {
        for (int index = delimiters.Count - 1; index >= 0; index--)
        {
            if (delimiters[index].Kind == TokenKind.OpenParen
                && delimiters[index].TokenIndex < beforeIndex)
            {
                return delimiters[index].TokenIndex;
            }
        }

        return -1;
    }

    private static IReadOnlyList<Candidate> CreatePortIoCandidates(CompletionAnalysis analysis)
    {
        return analysis.PortIoClause switch
        {
            PortIoClause.AddressKeyword => CreatePortIoKeywordCandidates("address"),
            PortIoClause.AddressOperand => CreatePortAddressClauseCandidates(),
            PortIoClause.DataClause => CreatePortIoKeywordCandidates(
                analysis.Method == "outputIO" ? "value" : "into"),
            PortIoClause.DataOperand => CreatePortDataClauseCandidates(),
            _ => Array.Empty<Candidate>(),
        };
    }

    private static IReadOnlyList<Candidate> CreatePortIoKeywordCandidates(string keyword)
    {
        // La búsqueda por categoría evita mezclar la palabra contextual con la
        // directiva `d.value` de .data, que comparte etiqueta.
        if (!LspCatalog.TryGetItem(keyword, "Contexto", out LspCompletionItem source))
        {
            return Array.Empty<Candidate>();
        }

        return new[]
        {
            FromCatalog(
                source,
                keyword,
                keyword,
                keyword,
                "Contexto",
                "00_" + keyword,
                "Contexto"),
        };
    }

    /// <summary>
    /// Direcciones válidas de la cláusula <c>address</c>: <c>gpr2:16</c> (DX,
    /// puertos de 1 o 2 bytes) y únicamente los puertos de 1 byte del catálogo
    /// (inmediato imm8); los puertos de 2 bytes se excluyen.
    /// </summary>
    private static IReadOnlyList<Candidate> CreatePortAddressClauseCandidates()
    {
        var candidates = new List<Candidate>
        {
            new(
                "gpr2:16",
                CompletionItemKind.Field,
                "Registro de dirección de puerto (DX) para puertos de 1 o 2 bytes",
                MarkupContent.Markdown(
                    "Registro de dirección de puerto (`DX`): admite puertos de 1 o 2 bytes "
                    + "cargados previamente con `gpr2.copy(port.X)` o `gpr2:16.copy(port.X)`."),
                "gpr2:16",
                "gpr2:16",
                "Registros",
                "00_gpr2:16",
                new FluentItemMetadata(
                    Category: "Registros",
                    Signature: "gpr2:16: dirección de puerto (DX)",
                    Description: "Registro de dirección de puerto (DX) para puertos de 1 o 2 bytes",
                    Inputs: "gpr2.copy(port.X)",
                    Modifies: "Lectura",
                    Returns: "DX (16 bits)")),
        };

        foreach (PortDescriptor port in LanguageCatalog.Ports)
        {
            if (!port.SupportsDirectAddress ||
                !LspCatalog.TryGetItem(port.CanonicalName, out LspCompletionItem source))
            {
                continue;
            }

            candidates.Add(FromCatalog(
                source,
                port.CanonicalName,
                port.CanonicalName,
                port.CanonicalName,
                "Puertos",
                "10_" + port.Name,
                source.Metadata?.Category ?? "Puertos"));
        }

        return candidates;
    }

    /// <summary>
    /// Datos válidos de <c>value</c>/<c>into</c>: únicamente el acumulador
    /// <c>gpr0:8</c> (AL), <c>gpr0:16</c> (AX) o <c>gpr0:32</c> (EAX).
    /// </summary>
    private static IReadOnlyList<Candidate> CreatePortDataClauseCandidates()
    {
        var candidates = new List<Candidate>();
        int order = 0;
        foreach (var (label, hardware, size) in new[]
                 {
                     ("gpr0:8", "AL", "1 byte"),
                     ("gpr0:16", "AX", "2 bytes"),
                     ("gpr0:32", "EAX", "4 bytes"),
                 })
        {
            order++;
            candidates.Add(new Candidate(
                label,
                CompletionItemKind.Field,
                hardware + " · " + size,
                MarkupContent.Markdown(
                    $"Acumulador `{hardware}` ({size}) para la cláusula de dato de "
                    + "`port.outputIO`/`port.inputIO`."),
                label,
                label,
                "Registros",
                order.ToString("D2") + "_" + label,
                new FluentItemMetadata(
                    Category: "Registros",
                    Signature: label + ": " + hardware,
                    Description: hardware + " · " + size,
                    Inputs: "Puerto E/S",
                    Modifies: "Acumulador " + hardware,
                    Returns: hardware)));
        }

        return candidates;
    }

    /// <summary>
    /// Catálogo completo de puertos (1 y 2 bytes) con su dirección hexadecimal y
    /// tamaño en el detalle: se ofrece dentro de <c>gprN.copy(port.</c>.
    /// </summary>
    private static IReadOnlyList<Candidate> CreatePortNameCandidates()
    {
        var candidates = new List<Candidate>();
        foreach (PortDescriptor port in LanguageCatalog.Ports)
        {
            if (!LspCatalog.TryGetItem(port.CanonicalName, out LspCompletionItem source))
            {
                continue;
            }

            candidates.Add(FromCatalog(
                source,
                port.CanonicalName,
                port.CanonicalName,
                port.CanonicalName,
                "Puertos",
                "03_" + port.CanonicalName,
                source.Metadata?.Category ?? "Puertos"));
        }

        return candidates;
    }

    /// <summary>
    /// Verbos de E/S por puertos tras <c>port.</c> en nivel de sentencia, con
    /// plantilla de inserción de la cláusula <c>address</c>.
    /// </summary>
    private static IReadOnlyList<Candidate> CreatePortIoVerbCandidates()
    {
        var candidates = new List<Candidate>();
        foreach (string verb in new[] { "outputIO", "inputIO" })
        {
            if (!LspCatalog.TryGetItem(verb + "($0)", out LspCompletionItem source))
            {
                continue;
            }

            string snippetKey = verb == "outputIO" ? "outputIO" : "inputIO";
            string insertion = LanguageCatalog.SnippetsByKey[snippetKey].Template["port.".Length..];
            candidates.Add(FromCatalog(
                source,
                verb,
                insertion,
                verb,
                "Verbos",
                "01_" + verb,
                source.Metadata?.Category ?? "Verbos"));
        }

        return candidates;
    }

    private enum PortIoClause
    {
        AddressKeyword,
        AddressOperand,
        DataClause,
        DataOperand,
        Done,
    }

    private static IReadOnlyList<Candidate> CreateMemoryDataCandidates(DocumentSnapshot snapshot)
    {
        var candidates = new List<Candidate>();
        foreach (DataSymbol data in CollectDataSymbols(snapshot))
        {
            candidates.Add(CreateDataCandidate(data));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateMagnitudeCandidates(
        MagnitudeUnitKind magnitudeKind = MagnitudeUnitKind.Any)
    {
        var candidates = new List<Candidate>();
        foreach (MagnitudeDescriptor magnitude in LanguageCatalog.Magnitudes)
        {
            bool allowed = magnitudeKind switch
            {
                // Los nombres canónicos son bit/byte/kiloBit…/kiloByte…: la
                // clasificación distingue 'bit' de 'byte' sin mayúsculas.
                MagnitudeUnitKind.Bit => magnitude.Name.Contains("bit", StringComparison.OrdinalIgnoreCase),
                MagnitudeUnitKind.Byte => magnitude.Name.Contains("byte", StringComparison.OrdinalIgnoreCase),
                _ => true,
            };

            if (!allowed ||
                !LspCatalog.TryGetItem(
                    magnitude.Name,
                    "Magnitudes",
                    out LspCompletionItem source))
            {
                continue;
            }

            candidates.Add(FromCatalog(
                source,
                magnitude.Name,
                magnitude.Name + ":$0",
                magnitude.Name,
                "Magnitudes",
                "00_" + magnitude.Name,
                source.Metadata?.Category ?? "Magnitudes"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateFlowCallCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        return CreateRoutineCandidates(snapshot, analysis, shortFormOnly: true);
    }

    private static IReadOnlyList<Candidate> CreateFlowContractCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        foreach (LocalRoutine routine in CollectRoutines(snapshot))
        {
            string detail = routine.HasReturn
                ? "Destino de contrato: " + routine.Name + " · " + routine.ReturnDisplay
                : "Destino de contrato: " + routine.Name;
            var metadata = new FluentItemMetadata(
                Category: "Rutinas",
                Signature: "c.target(" + routine.Name + ")",
                Description: "Rutina válida como destino de Ipr.flowCall.",
                Inputs: routine.ParameterCount == 0
                    ? "Ninguno"
                    : routine.ParameterCount.ToString() + " parámetro(s)",
                Modifies: routine.HasReturn ? routine.ReturnDisplay + " (retorno)" : "Stack",
                Returns: routine.HasReturn ? routine.ReturnDisplay ?? "gpr0" : "void");

            string fullContract = "c.target(" + routine.Name + ")";
            if (routine.Parameters.Count > 0)
            {
                var inputs = new List<string>(routine.Parameters.Count);
                foreach (LocalRoutineParameter parameter in routine.Parameters)
                {
                    string? expected = GetExpectedInputDisplay(parameter);
                    if (expected is null)
                    {
                        inputs.Clear();
                        break;
                    }

                    inputs.Add(expected);
                }

                if (inputs.Count == routine.Parameters.Count)
                {
                    fullContract += ".inputs(" + string.Join(", ", inputs) + ")";
                }
            }

            if (routine.ReturnDisplay is { } returnDisplay)
            {
                fullContract += ".output(" + returnDisplay + ")";
            }

            candidates.Add(new Candidate(
                fullContract,
                CompletionItemKind.Snippet,
                detail,
                MarkupContent.Markdown("Contrato completo de `" + routine.Name + "`."),
                fullContract + "$0",
                "c.target(" + routine.Name + ")",
                "Rutinas",
                "00_" + routine.Name,
                metadata));

            candidates.Add(new Candidate(
                routine.Name,
                CompletionItemKind.Function,
                detail,
                MarkupContent.Markdown("Destino canónico `c.target(" + routine.Name + ")`."),
                "c.target(" + routine.Name + ")",
                routine.Name,
                "Rutinas",
                "10_" + routine.Name,
                metadata));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateFlowTargetCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        return CreateRoutineCandidates(snapshot, analysis, shortFormOnly: false);
    }

    private static IReadOnlyList<Candidate> CreateFlowInputCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        if (string.IsNullOrEmpty(analysis.Receiver))
        {
            return Array.Empty<Candidate>();
        }

        LocalRoutine? routine = CollectRoutines(snapshot).FirstOrDefault(
            candidate => string.Equals(candidate.Name, analysis.Receiver, StringComparison.Ordinal));
        if (routine is null)
        {
            return Array.Empty<Candidate>();
        }

        int argumentIndex = FindFlowInputsArgumentIndex(
            snapshot.LexResult.Tokens,
            analysis.Prefix.EndOffset);
        if (argumentIndex < 0 || argumentIndex >= routine.Parameters.Count)
        {
            return Array.Empty<Candidate>();
        }

        LocalRoutineParameter parameter = routine.Parameters[argumentIndex];
        string? display = GetExpectedInputDisplay(parameter);
        if (display is null)
        {
            return Array.Empty<Candidate>();
        }

        var metadata = new FluentItemMetadata(
            Category: "Entradas",
            Signature: "c.inputs(" + display + ")",
            Description: "Entrada " + (argumentIndex + 1) + " esperada por la rutina `" + routine.Name + "`.",
            Inputs: display,
            Modifies: "Ninguno",
            Returns: display);
        return new[]
        {
            new Candidate(
                display,
                CompletionItemKind.Field,
                "Entrada esperada: " + display,
                MarkupContent.Markdown("La rutina `" + routine.Name + "` espera `" + display + "` para esta entrada."),
                display,
                display,
                "Entradas",
                "00_" + argumentIndex.ToString("D2"),
                metadata),
        };
    }

    private static IReadOnlyList<Candidate> CreateFlowOutputCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        if (string.IsNullOrEmpty(analysis.Receiver))
        {
            return Array.Empty<Candidate>();
        }

        LocalRoutine? routine = CollectRoutines(snapshot).FirstOrDefault(
            candidate => string.Equals(candidate.Name, analysis.Receiver, StringComparison.Ordinal));
        if (routine?.ReturnDisplay is not { } display)
        {
            return Array.Empty<Candidate>();
        }

        var metadata = new FluentItemMetadata(
            Category: "Salidas",
            Signature: "c.output(" + display + ")",
            Description: "Salida esperada por la rutina `" + routine.Name + "`.",
            Inputs: display,
            Modifies: "Ninguno",
            Returns: display);
        return new[]
        {
            new Candidate(
                display,
                CompletionItemKind.Field,
                "Salida esperada: " + display,
                MarkupContent.Markdown("La rutina `" + routine.Name + "` devuelve `" + display + "`."),
                display,
                display,
                "Salidas",
                "00_output",
                metadata),
        };
    }

    private static int FindFlowInputsArgumentIndex(
        IReadOnlyList<Token> tokens,
        int offset)
    {
        int opener = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Span.Start >= offset)
            {
                break;
            }

            if (token.Kind == TokenKind.OpenParen &&
                index > 0 &&
                IsIdentifierToken(tokens[index - 1].Kind) &&
                string.Equals(tokens[index - 1].Text, "inputs", StringComparison.Ordinal))
            {
                opener = index;
            }
        }

        if (opener < 0)
        {
            return -1;
        }

        int argumentIndex = 0;
        for (int index = opener + 1; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Span.Start >= offset)
            {
                break;
            }

            if (token.Kind == TokenKind.Comma)
            {
                argumentIndex++;
            }
        }

        return argumentIndex;
    }

    private static string? GetExpectedInputDisplay(LocalRoutineParameter parameter) => parameter.Bits switch
    {
        64 => "gpr" + parameter.RegisterIndex,
        32 => "gpr" + parameter.RegisterIndex + ":32",
        16 => "gpr" + parameter.RegisterIndex + ":16",
        8 => "gpr" + parameter.RegisterIndex + ":8",
        _ => null,
    };

    private static IReadOnlyList<Candidate> CreateRoutineCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis,
        bool shortFormOnly)
    {
        var candidates = new List<Candidate>();
        foreach (LocalRoutine routine in CollectRoutines(snapshot))
        {
            if (shortFormOnly && (routine.ParameterCount != 0 || routine.HasReturn))
            {
                continue;
            }

            string detail = routine.HasReturn
                ? "Rutina de usuario: " + routine.Name + " · " + routine.ReturnDisplay
                : "Rutina de usuario: " + routine.Name;
            var metadata = new FluentItemMetadata(
                Category: "Rutinas",
                Signature: "routine " + routine.Name,
                Description: "Rutina definida en el código actual.",
                Inputs: routine.ParameterCount switch
                {
                    0 => "Ninguno",
                    1 => "1 parámetro",
                    _ => $"{routine.ParameterCount} parámetros",
                },
                Modifies: routine.HasReturn ? routine.ReturnDisplay + " (retorno)" : "Stack",
                Returns: routine.HasReturn ? routine.ReturnDisplay ?? "gpr0" : "void");

            candidates.Add(new Candidate(
                routine.Name,
                CompletionItemKind.Function,
                detail,
                MarkupContent.Markdown("Invocación a la rutina definida `" + routine.Name + "`."),
                routine.Name,
                routine.Name,
                "Rutinas",
                "00_" + routine.Name,
                metadata));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateArgumentCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        if (analysis.Receiver == "frf" && IsFlagStateVerb(analysis.Method))
        {
            return CreateFlagStateArgumentCandidates();
        }

        return analysis.Method switch
        {
            "returns" => CreateReturnRegisterCandidates(),
            "id" => CreateRoutineIdentifierCandidates(snapshot, analysis),
            "loadAddress" => CreateMemoryDataCandidates(snapshot),
            "value" => CreateContextualKeywordCandidates("defaultValue"),
            "copy" => CreateCopyArgumentCandidates(snapshot, analysis),
            "copyUnsigned" =>
                CreateExtensionArgumentCandidates(snapshot, analysis),
            "copyBlock" => CreateCopyBlockArgumentCandidates(analysis),
            "fillBlock" => CreateFillBlockArgumentCandidates(),
            "conditionalCopy" =>
                CreateConditionalCopyArgumentCandidates(snapshot, analysis),
            "test" => CreateTestCandidates(snapshot, analysis),
            "compare" => CreateCompareCandidates(snapshot, analysis),
            "add" => CreateAddCandidates(snapshot, analysis),
            "bitExtract" => CreateBitExtractArgumentCandidates(snapshot, analysis),
            "exchange" or
            "sub" or "subWithBorrow" or
            "and" or "or" or "xor" =>
                CreateValueOperandCandidates(snapshot, analysis),
            "multiply" or "divide" =>
                CreatePairOperandCandidates(),
            "shiftLeft" or "shiftRightLogical" or
            "rotateLeft" or "rotateRight" =>
                CreateShiftArgumentCandidates(snapshot, analysis),
            "testBit" or "setBit" or "clearBit" or "toggleBit" =>
                CreateBitIndexArgumentCandidates(),
            "push" => CreateStackPushArgumentCandidates(snapshot, analysis),
            "pop" => CreateStackPopArgumentCandidates(analysis),
            "reserve" or "release" => CreateMagnitudeCandidates(MagnitudeUnitKind.Byte),
            // flowLoop solo admite una etiqueta local como destino.
            "flowLoop" => CreateLabelCandidates(analysis),
            _ => Array.Empty<Candidate>(),
        };
    }

    private static IReadOnlyList<Candidate> CreateBitExtractArgumentCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        string firstFull = PickLoaded(CollectLoadedGprs(snapshot, analysis.Prefix.EndOffset), "gpr0", fullOnly: true);
        string template = LanguageCatalog.SnippetsByKey["bitExtractArguments"].Template
            .Replace("${1:gpr0}", "${1:" + firstFull + "}", StringComparison.Ordinal);
        if (!string.Equals(firstFull, "gpr0", StringComparison.Ordinal))
        {
            template = template.Replace("${2:gpr9}", "${2:" + firstFull + "}", StringComparison.Ordinal);
        }
        var metadata = new FluentItemMetadata(
            Category: "Snippets",
            Signature: "bitExtract<bit:N>(from origen control posicion)",
            Description: "Origen y posición (control) del campo extraído.",
            Inputs: "gprN completos",
            Modifies: "Destino del bitExtract",
            Returns: string.Empty);
        return
        [
            new Candidate(
                "from ... control ...",
                CompletionItemKind.Snippet,
                "Forma canónica from origen control posición",
                MarkupContent.Markdown("Inserta `from " + firstFull + " control " + firstFull + "` con cursores en ambos operandos."),
                template,
                "from",
                "Snippet",
                "00_bitExtractArguments",
                metadata),
        ];
    }

    private static IReadOnlyList<Candidate> CreateTestCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        IReadOnlyList<Token> tokens = snapshot.LexResult.Tokens;
        int opener = FindTestArgumentOpener(tokens, analysis.Prefix.EndOffset);
        if (opener < 0)
        {
            return Array.Empty<Candidate>();
        }

        var written = tokens
            .Where(token => token.Span.Start >= tokens[opener].Span.End
                && token.Span.End <= analysis.Prefix.StartOffset)
            .ToArray();
        if (written.Length == 0)
        {
            string firstByte = PickLoaded(CollectLoadedGprs(snapshot, tokens[opener].Span.Start), "gpr0:8", ":8");
            var candidates = new List<Candidate>
            {
                CreateTestKeywordCandidate(
                    "value",
                    "value ${1:" + firstByte + "} mask ${2:bit:0}$0",
                    "valor de la prueba; forma con máscara"),
            };
            candidates.AddRange(CreateTestRegisterCandidates(width: null, valueRegister: null, valueWidth: 0, valueHigh8: false));
            return candidates;
        }

        if (!string.Equals(written[0].Text, "value", StringComparison.Ordinal))
        {
            return Array.Empty<Candidate>();
        }

        if (written.Length == 1)
        {
            return CreateTestRegisterCandidates(width: null, valueRegister: null, valueWidth: 0, valueHigh8: false);
        }

        int valueWidth = ParseTestValueWidth(written);
        if (written.Any(token => string.Equals(token.Text, "mask", StringComparison.Ordinal)))
        {
            int maskIndex = Array.FindIndex(written, token => string.Equals(token.Text, "mask", StringComparison.Ordinal));
            if (maskIndex == written.Length - 1)
            {
                bool valueHigh8 = written.Any(token => token.Kind == TokenKind.DotDot)
                    && written.Any(token => string.Equals(token.Text, "8", StringComparison.Ordinal));
                return CreateTestRegisterCandidates(valueWidth > 0 ? valueWidth : null, written.Skip(1).FirstOrDefault(), valueWidth, valueHigh8);
            }

            return Array.Empty<Candidate>();
        }

        return [CreateTestKeywordCandidate("mask", "mask ${1:bit:0}$0", "máscara del mismo ancho o bit:N")];
    }

    /// <summary>
    /// Localiza el paréntesis de argumentos de un <c>compare</c> canónico
    /// (tupla exacta de frf) anterior al offset indicado.
    /// </summary>
    private static int FindCompareArgumentOpener(IReadOnlyList<Token> tokens, int offset)
    {
        for (int index = tokens.Count - 2; index >= 1; index--)
        {
            if (tokens[index].Span.Start >= offset
                || !string.Equals(tokens[index].Text, "compare", StringComparison.Ordinal)
                || tokens[index + 1].Kind != TokenKind.OpenParen)
            {
                continue;
            }

            return IsCanonicalCompareTuple(tokens, index + 1) ? index + 1 : -1;
        }

        return -1;
    }

    private static bool IsCanonicalCompareTuple(IReadOnlyList<Token> tokens, int argumentOpener)
    {
        int methodIndex = argumentOpener - 1;
        if (methodIndex < 3
            || !string.Equals(tokens[methodIndex].Text, "compare", StringComparison.Ordinal)
            || tokens[methodIndex - 1].Kind != TokenKind.Dot
            || tokens[methodIndex - 2].Kind != TokenKind.CloseParen)
        {
            return false;
        }

        int tupleOpener = FindMatchingOpener(
            tokens,
            methodIndex - 2,
            TokenKind.OpenParen,
            TokenKind.CloseParen);
        if (tupleOpener < 0)
        {
            return false;
        }

        string tuple = string.Concat(tokens
            .Skip(tupleOpener)
            .Take(methodIndex - tupleOpener - 1)
            .Select(token => token.Text));
        return tuple == "(frf.zero;frf.carry;frf.overflow;frf.parity;frf.adjust)";
    }

    /// <summary>
    /// Candidatos dentro de <c>compare(...)</c>: primero <c>op1</c>, después la
    /// palabra contextual <c>with</c> y, tras ella, solo registros cargados del
    /// mismo ancho que <c>op1</c> (sin mezclas <c>:8..15</c> + REX).
    /// </summary>
    private static IReadOnlyList<Candidate> CreateCompareCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        IReadOnlyList<Token> tokens = snapshot.LexResult.Tokens;
        int opener = FindCompareArgumentOpener(tokens, analysis.Prefix.EndOffset);
        if (opener < 0)
        {
            return Array.Empty<Candidate>();
        }

        var written = tokens
            .Where(token => token.Span.Start >= tokens[opener].Span.End
                && token.Span.End <= analysis.Prefix.StartOffset)
            .ToArray();
        if (written.Length == 0)
        {
            return CreateCompareRegisterCandidates(width: null, op1Token: null, op1Index: -1, op1High8: false);
        }

        int withIndex = Array.FindIndex(
            written,
            token => string.Equals(token.Text, "with", StringComparison.Ordinal));
        if (withIndex < 0)
        {
            return [CreateCompareWithKeywordCandidate()];
        }

        if (withIndex == written.Length - 1)
        {
            var op1Tokens = written.Take(withIndex).ToArray();
            (int width, int index, bool high8) = ParseCompareOperand(op1Tokens);
            if (width == 0)
            {
                return Array.Empty<Candidate>();
            }

            return CreateCompareRegisterCandidates(width, op1Tokens[0], index, high8);
        }

        return Array.Empty<Candidate>();
    }

    /// <summary>
    /// Interpreta el primer operando ya escrito de <c>compare</c>: devuelve su
    /// ancho (0 si no es un gpr reconocible), índice físico y marca de porción
    /// alta <c>:8..15</c>.
    /// </summary>
    private static (int Width, int Index, bool High8) ParseCompareOperand(IReadOnlyList<Token> operandTokens)
    {
        if (operandTokens.Count < 1
            || !RegisterModel.TryGetGprIndex(operandTokens[0].Text, out int index))
        {
            return (0, -1, false);
        }

        if (operandTokens.Count < 3 || operandTokens[1].Kind != TokenKind.Colon
            || operandTokens[2].Kind != TokenKind.Integer)
        {
            return (64, index, false);
        }

        if (operandTokens[2].IntegerValue == 8
            && operandTokens.Count >= 5
            && operandTokens[3].Kind == TokenKind.DotDot
            && operandTokens[4].IntegerValue == 15)
        {
            return (8, index, true);
        }

        return operandTokens[2].IntegerValue is 8 or 16 or 32 or 64
            ? ((int Width, int Index, bool High8))((int)operandTokens[2].IntegerValue, index, false)
            : (0, index, false);
    }

    private static IReadOnlyList<Candidate> CreateCompareRegisterCandidates(
        int? width,
        Token? op1Token,
        int op1Index,
        bool op1High8)
    {
        var candidates = new List<Candidate>();
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            foreach (RegisterViewDescriptor view in gpr.ValidViews)
            {
                if (width.HasValue && view.Bits != width.Value)
                {
                    continue;
                }

                string label = gpr.Name + view.Suffix;
                if (op1Token is not null
                    && width == 8
                    && !IsTestRegisterPairCompatible(op1Token, 8, op1High8, label))
                {
                    continue;
                }

                if (LspCatalog.TryGetItem(label, out LspCompletionItem item))
                {
                    candidates.Add(FromCatalog(item, label, label, label, "Registros", "01_" + label, "Registros"));
                }
            }
        }

        return candidates;
    }

    private static Candidate CreateCompareWithKeywordCandidate()
    {
        var metadata = new FluentItemMetadata(
            "compare",
            "(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(...) ",
            "Palabra contextual que separa op1 de op2 y fija el orden de la resta (op1 - op2)",
            "dos registros gpr cargados del mismo ancho",
            "frf.zero, frf.carry, frf.overflow, frf.parity, frf.adjust",
            string.Empty,
            "ningún GPR se modifica");
        return new Candidate(
            "with",
            CompletionItemKind.Keyword,
            "Fija el orden de la resta: op1 - op2 (frf.below equivale a op1 < op2)",
            MarkupContent.Markdown("Introduce el segundo operando: `with op2`. Fuera de `compare(...)` es un identificador de usuario válido."),
            "with ${1:gpr2}$0",
            "with",
            "compare",
            "00_with",
            metadata);
    }

    /// <summary>
    /// Localiza el paréntesis de argumentos de un <c>add</c> canónico
    /// (tupla <c>(dst; frf.zero; ...)</c>) anterior al offset indicado.
    /// </summary>
    private static int FindAddArgumentOpener(IReadOnlyList<Token> tokens, int offset)
    {
        for (int index = tokens.Count - 2; index >= 1; index--)
        {
            if (tokens[index].Span.Start >= offset
                || !string.Equals(tokens[index].Text, "add", StringComparison.Ordinal)
                || tokens[index + 1].Kind != TokenKind.OpenParen)
            {
                continue;
            }

            return IsCanonicalAddTuple(tokens, index + 1) ? index + 1 : -1;
        }

        return -1;
    }

    private static bool IsCanonicalAddTuple(IReadOnlyList<Token> tokens, int argumentOpener)
    {
        int methodIndex = argumentOpener - 1;
        if (methodIndex < 3
            || !string.Equals(tokens[methodIndex].Text, "add", StringComparison.Ordinal)
            || tokens[methodIndex - 1].Kind != TokenKind.Dot
            || tokens[methodIndex - 2].Kind != TokenKind.CloseParen)
        {
            return false;
        }

        int tupleOpener = FindMatchingOpener(
            tokens,
            methodIndex - 2,
            TokenKind.OpenParen,
            TokenKind.CloseParen);
        if (tupleOpener < 0)
        {
            return false;
        }

        string tuple = string.Concat(tokens
            .Skip(tupleOpener)
            .Take(methodIndex - tupleOpener - 1)
            .Select(token => token.Text));
        const string flags = ";frf.zero;frf.carry;frf.overflow;frf.parity;frf.adjust)";
        return tuple.StartsWith("(gpr", StringComparison.Ordinal)
            && tuple.EndsWith(flags, StringComparison.Ordinal);
    }

    /// <summary>
    /// Candidatos dentro de <c>add(...)</c> (Decisión 0047): primero el
    /// <c>dst</c> de la tupla (en x64 <c>op1 == dst</c>), después la palabra
    /// contextual <c>plus</c>, luego operandos del mismo ancho que <c>dst</c>
    /// (<c>gpr</c>, <c>bit:N</c>, <c>símbolo.value.length</c> y
    /// <c>defaultValue</c>) y finalmente <c>plus frf.carry</c> para ADC.
    /// </summary>
    private static IReadOnlyList<Candidate> CreateAddCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        IReadOnlyList<Token> tokens = snapshot.LexResult.Tokens;
        int opener = FindAddArgumentOpener(tokens, analysis.Prefix.EndOffset);
        if (opener < 0)
        {
            return Array.Empty<Candidate>();
        }

        var written = tokens
            .Where(token => token.Span.Start >= tokens[opener].Span.End
                && token.Span.End <= analysis.Prefix.StartOffset)
            .ToArray();

        var destination = ParseAddDestination(tokens, opener);
        if (written.Length == 0)
        {
            return destination.Text is not null && LspCatalog.TryGetItem(destination.Text, out LspCompletionItem item)
                ? [FromCatalog(item, destination.Text, destination.Text, destination.Text, "Registros", "00_" + destination.Text, "Registros")]
                : Array.Empty<Candidate>();
        }

        int firstPlus = Array.FindIndex(
            written,
            token => string.Equals(token.Text, "plus", StringComparison.Ordinal));
        if (firstPlus < 0)
        {
            return [CreateAddPlusKeywordCandidate()];
        }

        if (firstPlus == written.Length - 1)
        {
            return CreateAddSecondOperandCandidates(snapshot, analysis, destination);
        }

        int secondPlus = Array.FindIndex(
            written,
            firstPlus + 1,
            token => string.Equals(token.Text, "plus", StringComparison.Ordinal));
        if (secondPlus < 0)
        {
            return [CreateAddCarryKeywordCandidate()];
        }

        return Array.Empty<Candidate>();
    }

    private static (int Width, int Index, bool High8, string? Text) ParseAddDestination(
        IReadOnlyList<Token> tokens,
        int argumentOpener)
    {
        int methodIndex = argumentOpener - 1;
        int tupleOpener = FindMatchingOpener(
            tokens,
            methodIndex - 2,
            TokenKind.OpenParen,
            TokenKind.CloseParen);
        if (tupleOpener < 0)
        {
            return (0, -1, false, null);
        }

        var dstTokens = new List<Token>();
        for (int index = tupleOpener + 1; index < methodIndex - 2; index++)
        {
            if (tokens[index].Kind == TokenKind.Semicolon)
            {
                break;
            }

            dstTokens.Add(tokens[index]);
        }

        var (width, gprIndex, high8) = ParseCompareOperand(dstTokens);
        return (width, gprIndex, high8,
            dstTokens.Count > 0 ? string.Concat(dstTokens.Select(token => token.Text)) : null);
    }

    private static IReadOnlyList<Candidate> CreateAddSecondOperandCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis,
        (int Width, int Index, bool High8, string? Text) destination)
    {
        var candidates = new List<Candidate>();
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            if (destination.Index >= 0 && gpr.Index == 4)
            {
                continue;
            }

            foreach (RegisterViewDescriptor view in gpr.ValidViews)
            {
                if (destination.Width > 0 && view.Bits != destination.Width)
                {
                    continue;
                }

                string label = gpr.Name + view.Suffix;
                if (destination.Width == 8)
                {
                    bool candidateHigh8 = view.Bits == 8 && label.EndsWith(":8..15", StringComparison.Ordinal);
                    bool candidateLow8WithRex = view.Bits == 8
                        && !candidateHigh8
                        && gpr.Index is >= 4 and <= 7;
                    if (destination.High8
                        ? gpr.Index >= 8 || candidateLow8WithRex
                        : candidateHigh8 && (destination.Index >= 8 || destination.Index is >= 4 and <= 7))
                    {
                        continue;
                    }
                }

                if (LspCatalog.TryGetItem(label, out LspCompletionItem item))
                {
                    candidates.Add(FromCatalog(item, label, label, label, "Registros", "01_" + label, "Registros"));
                }
            }
        }

        foreach (RoutineParameter parameter in analysis.Scope.Parameters)
        {
            if (destination.Width == 0 || parameter.Magnitude.Bits == destination.Width)
            {
                candidates.Add(CreateParameterCandidate(parameter));
            }
        }

        candidates.AddRange(CreateMagnitudeCandidates(MagnitudeUnitKind.Bit));
        foreach (DataSymbol data in CollectDataSymbols(snapshot))
        {
            string label = data.Name + ".value.length";
            candidates.Add(CreateDataCandidate(data) with
            {
                Label = label,
                Detail = $"Capacidad declarada de {data.Name}: {data.ByteSize} bytes",
                InsertText = label,
                FilterText = label,
            });
        }

        candidates.AddRange(CreateContextualKeywordCandidates("defaultValue"));
        return candidates
            .GroupBy(candidate => candidate.Label, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
    }

    private static Candidate CreateAddPlusKeywordCandidate()
    {
        var metadata = new FluentItemMetadata(
            "add",
            "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 [plus frf.carry])",
            "Palabra contextual que separa los operandos de ADD/ADC",
            "op1 debe coincidir con dst del receptor",
            "dst y las cinco banderas de frf",
            string.Empty,
            "frf.zero, frf.carry, frf.overflow, frf.parity, frf.adjust definidas");
        return new Candidate(
            "plus",
            CompletionItemKind.Keyword,
            "Introduce el segundo operando de 'add' (ADD)",
            MarkupContent.Markdown("Escribe `plus op2` para ADD o `plus op2 plus frf.carry` para ADC. Fuera de `add(...)` es un identificador de usuario válido."),
            "plus ${1:gpr1}$0",
            "plus",
            "add",
            "00_plus",
            metadata);
    }

    private static Candidate CreateAddCarryKeywordCandidate()
    {
        var metadata = new FluentItemMetadata(
            "add",
            "(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 plus frf.carry)",
            "Añade el acarreo previo frf.carry para seleccionar ADC",
            "op1, op2 y frf.carry definida (FASM4012 si no lo está)",
            "dst y las cinco banderas de frf",
            string.Empty,
            "frf.zero, frf.carry, frf.overflow, frf.parity, frf.adjust definidas");
        return new Candidate(
            "plus frf.carry",
            CompletionItemKind.Keyword,
            "Selecciona ADC: suma op1 + op2 + frf.carry",
            MarkupContent.Markdown("Añade `plus frf.carry` en posición final para emitir `ADC`. Con `defaultValue` emite `ADC r, 0` (`83 /2 00`)."),
            "plus frf.carry$0",
            "plus frf.carry",
            "add",
            "00_plus frf.carry",
            metadata);
    }

    private static int FindTestArgumentOpener(IReadOnlyList<Token> tokens, int offset)
    {
        for (int index = tokens.Count - 2; index >= 1; index--)
        {
            if (tokens[index].Span.Start >= offset
                || !string.Equals(tokens[index].Text, "test", StringComparison.Ordinal)
                || tokens[index + 1].Kind != TokenKind.OpenParen)
            {
                continue;
            }

            return IsCanonicalTestTuple(tokens, index + 1) ? index + 1 : -1;
        }

        return -1;
    }

    private static bool IsCanonicalTestTuple(IReadOnlyList<Token> tokens, int argumentOpener)
    {
        int methodIndex = argumentOpener - 1;
        if (methodIndex < 2
            || !string.Equals(tokens[methodIndex].Text, "test", StringComparison.Ordinal)
            || tokens[methodIndex - 1].Kind != TokenKind.Dot
            || tokens[methodIndex - 2].Kind != TokenKind.CloseParen)
        {
            return false;
        }

        int tupleOpener = FindMatchingOpener(
            tokens,
            methodIndex - 2,
            TokenKind.OpenParen,
            TokenKind.CloseParen);
        if (tupleOpener < 0)
        {
            return false;
        }

        string tuple = string.Concat(tokens
            .Skip(tupleOpener)
            .Take(methodIndex - tupleOpener - 1)
            .Select(token => token.Text));
        return tuple == "(frf.zero;frf.parity;frf.carry(0);frf.overflow(0))";
    }

    private static int ParseTestValueWidth(IReadOnlyList<Token> written)
    {
        if (written.Count < 2 || !RegisterModel.TryGetGprIndex(written[1].Text, out _))
        {
            return 0;
        }

        if (written.Count < 4 || written[2].Kind != TokenKind.Colon
            || written[3].Kind != TokenKind.Integer)
        {
            return 64;
        }

        if (written[3].IntegerValue == 8
            && written.Count >= 6
            && written[4].Kind == TokenKind.DotDot
            && written[5].IntegerValue == 15)
        {
            return 8;
        }

        return written[3].IntegerValue is 8 or 16 or 32
            ? (int)written[3].IntegerValue
            : 0;
    }

    private static IReadOnlyList<Candidate> CreateTestRegisterCandidates(int? width, Token? valueRegister, int valueWidth, bool valueHigh8)
    {
        var candidates = new List<Candidate>();
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            foreach (RegisterViewDescriptor view in gpr.ValidViews)
            {
                if (width.HasValue && view.Bits != width.Value)
                {
                    continue;
                }

                string label = gpr.Name + view.Suffix;
                if (valueRegister is not null
                    && !IsTestRegisterPairCompatible(valueRegister, valueWidth, valueHigh8, label))
                {
                    continue;
                }

                if (LspCatalog.TryGetItem(label, out LspCompletionItem item))
                {
                    candidates.Add(FromCatalog(item, label, label, label, "Registros", "01_" + label, "Registros"));
                }
            }
        }

        if (width.HasValue)
        {
            int maxBit = width.Value == 64 ? 31 : width.Value - 1;
            for (int index = 0; index <= maxBit; index++)
            {
                string bit = "bit:" + index;
                candidates.Add(CreateTestKeywordCandidate(bit, bit, $"Máscara de un bit (ancho {width.Value})"));
            }
        }

        return candidates;
    }

    private static bool IsTestRegisterPairCompatible(
        Token valueRegister,
        int valueWidth,
        bool valueHigh8,
        string maskName)
    {
        if (!RegisterModel.TryGetGprIndex(valueRegister.Text, out int valueIndex)
            || !RegisterModel.TryGetGprIndex(maskName, out int maskIndex))
        {
            return true;
        }

        bool maskHigh8 = maskName.EndsWith(":8..15", StringComparison.Ordinal);
        bool maskLow8 = maskName.EndsWith(":8", StringComparison.Ordinal) && !maskHigh8;
        if (valueHigh8)
        {
            return maskIndex < 8
                && !(maskLow8 && maskIndex is >= 4 and <= 7);
        }

        if (!maskHigh8)
        {
            return true;
        }

        return valueWidth != 64
            && valueIndex < 8
            && !(valueWidth == 8 && valueIndex is >= 4 and <= 7);
    }

    private static Candidate CreateTestKeywordCandidate(string label, string insertion, string detail)
    {
        var metadata = new FluentItemMetadata(
            "test",
            "(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(...) ",
            detail,
            "registros gpr cargados",
            "frf.zero, frf.parity, frf.carry=0, frf.overflow=0",
            string.Empty,
            "ZF/PF calculadas; CF/OF=0");
        return new Candidate(
            label,
            label == "value" || label == "mask" ? CompletionItemKind.Keyword : CompletionItemKind.Value,
            detail,
            MarkupContent.Markdown(detail),
            insertion,
            label,
            "test",
            "00_" + label,
            metadata);
    }

    private static IReadOnlyList<Candidate> CreateCopyArgumentCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        if (analysis.ReceiverPath.Shape == ReceiverShape.Port)
        {
            return CreatePortCopyArgumentCandidates();
        }

        var candidates = new List<Candidate>(CreateValueOperandCandidates(snapshot, analysis));
        bool isRegisterReceiver = TryGetReceiverShape(
            analysis.ReceiverPath,
            analysis.Scope,
            out ReceiverShape receiverShape) &&
            receiverShape == ReceiverShape.Register;
        if (analysis.ReceiverPath.Shape == ReceiverShape.Memory)
        {
            // Core no admite copia directa memoria → memoria.
            candidates = candidates
                .Where(candidate => !candidate.InsertText.StartsWith("[", StringComparison.Ordinal))
                .ToList();
        }
        else if (isRegisterReceiver &&
            TryGetReceiverBits(analysis) == 64 &&
            LspCatalog.TryGetItem("ipr.current", out LspCompletionItem current))
        {
            candidates.Add(FromCatalog(
                current,
                "ipr.current",
                "ipr.current",
                "ipr.current",
                "Registros",
                "02_ipr.current",
                current.Metadata?.Category ?? "Registros"));
        }

        if (isRegisterReceiver)
        {
            candidates.AddRange(CreateContextualKeywordCandidates("defaultValue"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreatePortCopyArgumentCandidates()
    {
        if (!LspCatalog.TryGetItem("gpr0:8", out LspCompletionItem source))
        {
            return Array.Empty<Candidate>();
        }

        return new[]
        {
            FromCatalog(
                source,
                "gpr0:8",
                "gpr0:8",
                "gpr0:8",
                "Registros",
                "00_gpr0:8",
                source.Metadata?.Category ?? "Registros"),
        };
    }

    private static IReadOnlyList<Candidate> CreateCopyBlockArgumentCandidates(
        CompletionAnalysis analysis)
    {
        if (analysis.ReceiverPath.Bits is not { } bits ||
            bits <= 0 ||
            bits % 8 != 0)
        {
            return Array.Empty<Candidate>();
        }

        long bytes = bits / 8;
        string label = $"byte:{bytes} [gpr6]";
        return new[]
        {
            new Candidate(
                label,
                CompletionItemKind.Field,
                "Origen de bloque: gpr6",
                MarkupContent.Markdown("Origen canónico de `copyBlock`: `byte:N [gpr6]`."),
                label,
                "byte:" + bytes,
                "Memoria",
                "00_copyBlock",
                new FluentItemMetadata(
                    Category: "Memoria",
                    Signature: label,
                    Description: "Bloque de origen para copyBlock.",
                    Inputs: label,
                    Modifies: "gpr1, gpr6, gpr7",
                    Returns: "void")),
        };
    }

    private static IReadOnlyList<Candidate> CreateFillBlockArgumentCandidates()
    {
        if (!LspCatalog.TryGetItem("gpr0:8", out LspCompletionItem source))
        {
            return Array.Empty<Candidate>();
        }

        return new[]
        {
            FromCatalog(
                source,
                "gpr0:8",
                "gpr0:8",
                "gpr0:8",
                "Registros",
                "00_gpr0:8",
                source.Metadata?.Category ?? "Registros"),
        };
    }

    private static IReadOnlyList<Candidate> CreatePairOperandCandidates()
    {
        var candidates = new List<Candidate>();
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            if (!LspCatalog.TryGetItem(gpr.Name, out LspCompletionItem source))
            {
                continue;
            }

            candidates.Add(FromCatalog(
                source,
                gpr.Name,
                gpr.Name,
                gpr.Name,
                "Registros",
                "01_" + gpr.Name,
                source.Metadata?.Category ?? "Registros"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateValueOperandCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        int? receiverBits = TryGetReceiverBits(analysis);

        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            foreach (RegisterViewDescriptor view in gpr.ValidViews)
            {
                if (receiverBits.HasValue && view.Bits != receiverBits.Value)
                {
                    continue;
                }

                string label = gpr.Name + view.Suffix;
                if (!LspCatalog.TryGetItem(label, out LspCompletionItem source))
                {
                    continue;
                }

                candidates.Add(FromCatalog(
                    source,
                    label,
                    label,
                    label,
                    "Registros",
                    "01_" + label,
                    source.Metadata?.Category ?? "Registros"));
            }
        }

        foreach (RoutineParameter parameter in analysis.Scope.Parameters)
        {
            if (receiverBits.HasValue && parameter.Magnitude.Bits != receiverBits.Value)
            {
                continue;
            }

            candidates.Add(CreateParameterCandidate(parameter));
        }

        foreach (DataSymbol data in CollectDataSymbols(snapshot))
        {
            if (receiverBits.HasValue && data.BitSize != receiverBits.Value)
            {
                continue;
            }

            candidates.Add(CreateDataCandidate(data) with
            {
                InsertText = "[" + data.Name + "]",
            });
        }

        return candidates
            .Where(candidate => IsHigh8Low8Compatible(analysis.ReceiverPath, candidate))
            .GroupBy(candidate => candidate.Label, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
    }

    private static bool IsHigh8Low8Compatible(
        ReceiverPath receiver,
        Candidate candidate)
    {
        bool receiverIsHigh8 =
            receiver.Members.Count == 1 &&
            receiver.Members[0] == ":8..15" &&
            IsFullGprName(receiver.Base);
        bool receiverIsConflictingLow8 =
            receiver.Members.Count == 1 &&
            receiver.Members[0] == ":8" &&
            TryGetGprNumber(receiver.Base) is >= 4 and <= 7;

        if (!receiverIsHigh8 && !receiverIsConflictingLow8)
        {
            return true;
        }

        string label = candidate.Label;
        int separator = label.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 ||
            TryGetGprNumber(label[..separator]) is not int candidateRegister)
        {
            return true;
        }

        string suffix = label[separator..];
        bool candidateIsHigh8 =
            suffix == ":8..15" && candidateRegister is >= 0 and <= 3;
        bool candidateIsConflictingLow8 =
            suffix == ":8" && candidateRegister is >= 4 and <= 7;

        return !((receiverIsHigh8 && candidateIsConflictingLow8) ||
            (receiverIsConflictingLow8 && candidateIsHigh8));
    }

    private static int? TryGetGprNumber(string name) =>
        RegisterModel.TryGetGprIndex(name, out int index) &&
        index >= 0 &&
        index < LanguageCatalog.Gprs.Count
            ? index
            : null;

    private static IReadOnlyList<Candidate> CreateExtensionArgumentCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        int? receiverBits = TryGetReceiverBits(analysis);
        if (!receiverBits.HasValue || receiverBits.Value <= 8)
        {
            return candidates;
        }

        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            foreach (RegisterViewDescriptor view in gpr.ValidViews)
            {
                // El codificador de Core admite fuentes de 1, 2 o 4 bytes. La
                // comparación con el ancho destino no es una regla del
                // lenguaje: una extensión a 16/32/64 bits puede partir de
                // cualquiera de esos anchos.
                if (view.Bits is not (8 or 16 or 32))
                {
                    continue;
                }

                string label = gpr.Name + view.Suffix;
                if (!LspCatalog.TryGetItem(label, out LspCompletionItem source))
                {
                    continue;
                }

                candidates.Add(FromCatalog(
                    source,
                    label,
                    label,
                    label,
                    "Registros",
                    "01_" + label,
                    source.Metadata?.Category ?? "Registros"));
            }
        }

        foreach (RoutineParameter parameter in analysis.Scope.Parameters)
        {
            if (parameter.Magnitude.Bits is not (8 or 16 or 32))
            {
                continue;
            }

            candidates.Add(CreateParameterCandidate(parameter));
        }

        foreach (DataSymbol data in CollectDataSymbols(snapshot))
        {
            if (data.BitSize is not (8 or 16 or 32))
            {
                continue;
            }

            candidates.Add(CreateDataCandidate(data) with
            {
                InsertText = "[" + data.Name + "]",
            });
        }

        return candidates
            .Where(candidate => IsHigh8Low8Compatible(analysis.ReceiverPath, candidate))
            .ToArray();
    }

    private static IReadOnlyList<Candidate> CreateConditionalCopyArgumentCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var conditions = LanguageCatalog.Flags
            .Select(flag => "frf." + flag.Name)
            .Concat(LanguageCatalog.FlagAliases.Select(alias => "frf." + alias.Alias))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(condition => condition, StringComparer.Ordinal)
            .ToArray();

        var candidates = new List<Candidate>();
        foreach (Candidate source in CreateValueOperandCandidates(snapshot, analysis))
        {
            foreach (string condition in conditions)
            {
                candidates.Add(source with
                {
                    Label = source.Label + " if " + condition,
                    Detail = source.Detail + " · condición " + condition,
                    InsertText = source.InsertText + " if " + condition,
                    FilterText = source.FilterText,
                    SortText = source.SortText + "_" + condition,
                    Metadata = source.Metadata with
                    {
                        Description = source.Metadata.Description + " · condición " + condition,
                    },
                });
            }
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateShiftArgumentCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>(
            CreateMagnitudeCandidates(MagnitudeUnitKind.Bit));

        // El contador variable de x64 es exactamente CL (`gpr1:8`).
        if (LspCatalog.TryGetItem("gpr1:8", out LspCompletionItem source))
        {
            candidates.Add(FromCatalog(
                source,
                "gpr1:8",
                "gpr1:8",
                "gpr1:8",
                "Registros",
                "90_gpr1:8",
                source.Metadata?.Category ?? "Registros"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateBitIndexArgumentCandidates()
    {
        return CreateMagnitudeCandidates(MagnitudeUnitKind.Bit);
    }

    private static int? TryGetReceiverBits(CompletionAnalysis analysis)
    {
        ReceiverPath path = analysis.ReceiverPath;
        if (path.Shape is ReceiverShape.Memory or ReceiverShape.Port or ReceiverShape.Pair)
        {
            return path.Bits;
        }

        string receiver = path.Base;
        if (LanguageCatalog.Gprs.Any(gpr =>
                string.Equals(gpr.Name, receiver, StringComparison.Ordinal)))
        {
            if (path.Members.Count == 0)
            {
                return 64;
            }

            if (path.Members.Count != 1 ||
                !IsValidGprView(receiver, path.Members[0]) ||
                !TryParseSliceSuffix(path.Members[0], out _, out int receiverBits))
            {
                return null;
            }

            return receiverBits;
        }

        RoutineParameter? parameter = analysis.Scope.Parameters.FirstOrDefault(
            candidate => string.Equals(candidate.Name, receiver, StringComparison.Ordinal));
        return parameter?.Magnitude.Bits is { } bits ? checked((int)bits) : null;
    }

    private static IReadOnlyList<Candidate> CreateStackPushArgumentCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        var candidates = new List<Candidate>();
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            foreach (RegisterViewDescriptor view in gpr.ValidViews)
            {
                string label = gpr.Name + view.Suffix;
                if (!LspCatalog.TryGetItem(label, out LspCompletionItem source))
                {
                    continue;
                }

                candidates.Add(FromCatalog(
                    source,
                    label,
                    label,
                    label,
                    "Registros",
                    "01_" + label,
                    source.Metadata?.Category ?? "Registros"));
            }
        }

        foreach (RoutineParameter parameter in analysis.Scope.Parameters)
        {
            candidates.Add(CreateParameterCandidate(parameter));
        }

        if (LspCatalog.TryGetItem("frf", out LspCompletionItem frf))
        {
            candidates.Add(FromCatalog(
                frf,
                "frf",
                "frf",
                "frf",
                "Registros",
                "02_frf",
                frf.Metadata?.Category ?? "Registros"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateStackPopArgumentCandidates(
        CompletionAnalysis analysis)
    {
        if (!LspCatalog.TryGetItem("Stack", out LspCompletionItem stack))
        {
            return Array.Empty<Candidate>();
        }

        return new[]
        {
            FromCatalog(
                stack,
                "Stack",
                "Stack",
                "Stack",
                "Registros",
                "00_Stack",
                stack.Metadata?.Category ?? "Registros"),
        };
    }

    private static IReadOnlyList<Candidate> CreateFlagStateArgumentCandidates()
    {
        var candidates = new List<Candidate>
        {
            new(
                "0",
                CompletionItemKind.Value,
                "Estado de bandera: 0",
                MarkupContent.Markdown("Estado apagado de la bandera."),
                "0",
                "0",
                "Literales",
                "00_0",
                new FluentItemMetadata(
                    Category: "Literales",
                    Signature: "0",
                    Description: "Estado apagado de la bandera.",
                    Inputs: "Ninguno",
                    Modifies: "frf",
                    Returns: "0")),
            new(
                "1",
                CompletionItemKind.Value,
                "Estado de bandera: 1",
                MarkupContent.Markdown("Estado encendido de la bandera."),
                "1",
                "1",
                "Literales",
                "01_1",
                new FluentItemMetadata(
                    Category: "Literales",
                    Signature: "1",
                    Description: "Estado encendido de la bandera.",
                    Inputs: "Ninguno",
                    Modifies: "frf",
                    Returns: "1")),
        };

        // Core admite el estado `not` para todas las banderas de estado.
        if (LspCatalog.TryGetItem("not", "Contexto", out LspCompletionItem not))
        {
            candidates.Add(FromCatalog(
                not,
                "not",
                "not",
                "not",
                "Literales",
                "02_not",
                not.Metadata?.Category ?? "Literales"));
        }

        return candidates;
    }

    private static IReadOnlyList<Candidate> CreateRoutineIdentifierCandidates(
        DocumentSnapshot snapshot,
        CompletionAnalysis analysis)
    {
        if (!string.Equals(analysis.ContextLabel, "Rutina · id", StringComparison.Ordinal))
        {
            return Array.Empty<Candidate>();
        }

        if (string.Equals(analysis.ContextLabel, "Dato · id", StringComparison.Ordinal))
        {
            // Los nombres nuevos no tienen una entrada fija en el catálogo. No
            // se propone una rutina existente como si fuera una declaración
            // nueva de datos.
            return Array.Empty<Candidate>();
        }

        HashSet<string> existingRoutines = CollectRoutines(snapshot)
            .Select(routine => routine.Name)
            .ToHashSet(StringComparer.Ordinal);
        string? currentName = analysis.Scope.Definition?.Name?.Text;
        if (currentName is not null)
        {
            existingRoutines.Add(currentName);
        }

        return CreateRoutineCandidates(snapshot, analysis, shortFormOnly: false)
            .Where(candidate => !existingRoutines.Contains(candidate.InsertText))
            .ToArray();
    }

    private static IReadOnlyList<Candidate> CreateContextualKeywordCandidates(string keyword)
    {
        if (!LspCatalog.TryGetItem(keyword, out LspCompletionItem source))
        {
            return Array.Empty<Candidate>();
        }

        return new[]
        {
            FromCatalog(
                source,
                keyword,
                keyword,
                keyword,
                "Contexto",
                "00_" + keyword,
                source.Metadata?.Category ?? "Contexto"),
        };
    }

    private static IReadOnlyList<Candidate> CreateReturnRegisterCandidates()
    {
        var candidates = new List<Candidate>();
        foreach (GprDescriptor gpr in LanguageCatalog.Gprs)
        {
            for (int viewIndex = 0; viewIndex < gpr.ValidViews.Length; viewIndex++)
            {
                RegisterViewDescriptor view = gpr.ValidViews[viewIndex];
                string label = gpr.Name + view.Suffix;
                if (!LspCatalog.TryGetItem(label, out LspCompletionItem source))
                {
                    continue;
                }

                candidates.Add(FromCatalog(
                    source,
                    label,
                    label,
                    label,
                    "Registros",
                    viewIndex.ToString("D2") + "_" + label,
                    source.Metadata?.Category ?? "Registros"));
            }
        }

        return candidates;
    }

    private static void AddDirective(
        ICollection<Candidate> candidates,
        string label,
        string directiveName,
        string filter,
        string sortText)
    {
        if (!LspCatalog.TryGetItem(directiveName, out LspCompletionItem source))
        {
            return;
        }

        candidates.Add(FromCatalog(
            source,
            label,
            directiveName,
            filter,
            "Directivas",
            sortText,
            source.Metadata?.Category ?? "Directivas"));
    }

    private static void AddDirectiveStatement(
        ICollection<Candidate> candidates,
        string label,
        string directiveName,
        string filter,
        string sortText)
    {
        if (!LspCatalog.TryGetItem(directiveName, out LspCompletionItem source))
        {
            return;
        }

        candidates.Add(FromCatalog(
            source,
            label,
            label,
            filter,
            "Directivas",
            sortText,
            source.Metadata?.Category ?? "Directivas"));
    }

    private static Candidate CreateDataCandidate(DataSymbol data)
    {
        var metadata = new FluentItemMetadata(
            Category: "Datos",
            Signature: $"{data.Name}: {data.Capacity.Display}",
            Description: "Símbolo declarado en .data.",
            Inputs: "Ninguno",
            Modifies: "Memoria de datos",
            Returns: $"{data.ByteSize} bytes ({data.BitSize} bits)");

        return new Candidate(
            data.Name,
            CompletionItemKind.Field,
            $"Dato: {data.Name} · {data.ByteSize} bytes",
            MarkupContent.Markdown($"Símbolo de datos `{data.Name}` con capacidad {data.Capacity.Display}."),
            data.Name,
            data.Name,
            "Datos",
            "00_" + data.Name,
            metadata);
    }

    private static Candidate CreateParameterCandidate(RoutineParameter parameter)
    {
        var metadata = new FluentItemMetadata(
            Category: "Parámetros",
            Signature: $"{parameter.Name}: {parameter.Magnitude.Display}",
            Description: "Alias de entrada de la rutina actual.",
            Inputs: "Ninguno",
            Modifies: $"gpr{parameter.RegisterIndex}",
            Returns: parameter.Magnitude.Display);

        return new Candidate(
            parameter.Name,
            CompletionItemKind.Variable,
            $"Parámetro: {parameter.Name} · {parameter.Magnitude.Display}",
            MarkupContent.Markdown($"Parámetro `{parameter.Name}` de la rutina actual."),
            parameter.Name,
            parameter.Name,
            "Parámetros",
            "00_" + parameter.Name,
            metadata);
    }

    private static Candidate FromCatalog(
        LspCompletionItem source,
        string label,
        string insertion,
        string filter,
        string category,
        string sortText,
        string metadataCategory)
    {
        FluentItemMetadata metadata = source.Metadata ?? new FluentItemMetadata(
            Category: metadataCategory,
            Signature: label,
            Description: source.Detail ?? label,
            Inputs: "Ninguno",
            Modifies: "Ninguno",
            Returns: "void");

        return new Candidate(
            label,
            source.Kind,
            source.Detail,
            source.Documentation,
            insertion,
            filter,
            category,
            sortText,
            metadata);
    }

    private static int MatchScore(Candidate candidate, string prefix)
    {
        if (prefix.Length == 0)
        {
            return 0;
        }

        string filter = candidate.FilterText;
        if (string.Equals(filter, prefix, StringComparison.Ordinal))
        {
            return 0;
        }

        return filter.StartsWith(prefix, StringComparison.Ordinal) ? 1 : -1;
    }

    private static IReadOnlyList<LocalRoutine> CollectRoutines(DocumentSnapshot snapshot)
    {
        var routines = new List<LocalRoutine>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (snapshot.SemanticResult is { } semantic)
        {
            foreach (RoutineSymbol routine in semantic.Symbols.Routines)
            {
                if (routine.Name is not { Length: > 0 } name || seen.Contains(name))
                {
                    continue;
                }

                int declaredParameterCount = routine.Definition.Run?.Parameters.Count ?? 0;
                bool validReturn = routine.ReturnsExpression is null || routine.Returns is not null;
                bool validParameters = declaredParameterCount == routine.Parameters.Count;
                if (!validReturn ||
                    !validParameters ||
                    HasErrorOverlapping(snapshot, routine.Definition.Span))
                {
                    continue;
                }

                seen.Add(name);
                routines.Add(new LocalRoutine(
                    name,
                    routine.Parameters.Count,
                    routine.Returns is not null,
                    routine.Parameters
                        .Select(parameter => new LocalRoutineParameter(
                            parameter.RegisterIndex,
                            checked((int)parameter.Magnitude.Bits)))
                        .ToArray(),
                    routine.Returns?.Display));
            }
        }

        if (snapshot.ParseResult.Root.Execute is { } execute)
        {
            foreach (RoutineDefinitionSyntax definition in execute.Routines)
            {
                if (definition.Name is not { } nameToken || seen.Contains(nameToken.Text))
                {
                    continue;
                }

                if (LanguageCatalog.LegacyNames.ContainsKey(nameToken.Text) ||
                    HasErrorOverlapping(snapshot, definition.Span) ||
                    !TryCreateLocalRoutine(definition, out LocalRoutine? routine))
                {
                    continue;
                }

                seen.Add(nameToken.Text);
                routines.Add(routine!);
            }
        }

        return routines;
    }

    private static bool TryCreateLocalRoutine(
        RoutineDefinitionSyntax definition,
        out LocalRoutine? routine)
    {
        routine = null;
        if (definition.Name is not { } nameToken)
        {
            return false;
        }

        var parameters = new List<LocalRoutineParameter>();
        if (definition.Run is { } run)
        {
            if (run.Parameters.Count > RegisterModel.MaxParameters)
            {
                return false;
            }

            for (int index = 0; index < run.Parameters.Count; index++)
            {
                if (run.Parameters[index].Magnitude is not { } magnitudeSyntax ||
                    !MagnitudeInfo.TryCreate(magnitudeSyntax, out MagnitudeInfo magnitude) ||
                    magnitude.Bits > 64)
                {
                    return false;
                }

                int register = RegisterModel.InputRegister(index);
                if (register < 0)
                {
                    return false;
                }

                parameters.Add(new LocalRoutineParameter(
                    register,
                    checked((int)magnitude.Bits)));
            }
        }

        string? returnDisplay = null;
        if (definition.Returns is { } returns)
        {
            if (!RegisterModel.TryResolve(returns, out RegisterReference reference) ||
                !reference.IsGpr ||
                reference.View == RegisterView.Invalid)
            {
                return false;
            }

            returnDisplay = reference.Display;
        }

        routine = new LocalRoutine(
            nameToken.Text,
            parameters.Count,
            returnDisplay is not null,
            parameters,
            returnDisplay);
        return true;
    }

    private static IReadOnlyList<DataSymbol> CollectDataSymbols(DocumentSnapshot snapshot)
    {
        var symbols = new List<DataSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var definitions = new Dictionary<string, DataDefinitionSyntax>(StringComparer.Ordinal);
        if (snapshot.ParseResult.Root.Data is { } dataSection)
        {
            foreach (DataDefinitionSyntax definition in dataSection.Definitions)
            {
                if (definition.Name is { } name)
                {
                    definitions.TryAdd(name.Text, definition);
                }
            }
        }

        if (snapshot.SemanticResult is { } semantic)
        {
            foreach (DataSymbol symbol in semantic.Symbols.DataSymbols)
            {
                if (seen.Contains(symbol.Name))
                {
                    continue;
                }

                CoreTextSpan span = definitions.TryGetValue(symbol.Name, out DataDefinitionSyntax? definition)
                    ? definition.Span
                    : symbol.Declaration.Span;
                if (HasErrorOverlapping(snapshot, span))
                {
                    continue;
                }

                seen.Add(symbol.Name);
                symbols.Add(symbol);
            }
        }

        if (snapshot.ParseResult.Root.Data is { } data)
        {
            foreach (DataDefinitionSyntax definition in data.Definitions)
            {
                if (definition.Name is not { } nameToken || seen.Contains(nameToken.Text))
                {
                    continue;
                }

                if (HasErrorOverlapping(snapshot, definition.Span) ||
                    !MagnitudeInfo.TryCreate(definition.Capacity, out MagnitudeInfo info))
                {
                    continue;
                }

                seen.Add(nameToken.Text);
                symbols.Add(new DataSymbol(nameToken.Text, info, nameToken));
            }
        }

        return symbols;
    }

    private static bool HasErrorOverlapping(DocumentSnapshot snapshot, CoreTextSpan span)
    {
        foreach (LspDiagnostic diagnostic in snapshot.Diagnostics)
        {
            if (diagnostic.Severity != DiagnosticSeverity.Error)
            {
                continue;
            }

            int diagnosticStart = snapshot.Lines.ToOffset(diagnostic.Range.Start);
            int diagnosticEnd = snapshot.Lines.ToOffset(diagnostic.Range.End);
            // Los spans son semiabiertos: [start, end). Un diagnóstico que
            // termina exactamente en span.Start no se solapa y otro que
            // empieza en span.End tampoco.
            if (diagnosticStart < span.End && diagnosticEnd > span.Start)
            {
                return true;
            }
        }

        return false;
    }

    private static RoutineScope FindRoutineScope(DocumentSnapshot snapshot, int offset)
    {
        RoutineDefinitionSyntax? definition = null;
        if (snapshot.ParseResult.Root.Execute is { } execute)
        {
            foreach (RoutineDefinitionSyntax candidate in execute.Routines)
            {
                // Los spans del AST son semiabiertos. El caret situado justo
                // después de `rt.define(...)` ya pertenece al bloque de
                // rutinas, no al contrato de la rutina anterior.
                bool contains = candidate.Span.Start < offset && offset < candidate.Span.End;
                bool bodyContains = candidate.Run?.Body is { } body &&
                    body.Span.Start < offset && offset < body.Span.End;
                if (!contains && !bodyContains)
                {
                    continue;
                }

                if (definition is null || candidate.Span.Start > definition.Span.Start)
                {
                    definition = candidate;
                }
            }
        }

        if (definition is null)
        {
            return RoutineScope.Empty;
        }

        RoutineSymbol? semanticRoutine = null;
        if (snapshot.SemanticResult is { } semantic)
        {
            semanticRoutine = semantic.Symbols.Routines.FirstOrDefault(routine =>
                routine.Definition.Span.Start == definition.Span.Start &&
                routine.Definition.Span.End == definition.Span.End);
        }

        IReadOnlyList<RoutineParameter> parameters;
        if (semanticRoutine is not null)
        {
            parameters = semanticRoutine.Parameters;
        }
        else
        {
            var parsedParameters = new List<RoutineParameter>();
            if (definition.Run is { } run)
            {
                for (int index = 0; index < run.Parameters.Count; index++)
                {
                    LambdaParameterSyntax parameter = run.Parameters[index];
                    if (parameter.Magnitude is null ||
                        !MagnitudeInfo.TryCreate(parameter.Magnitude, out MagnitudeInfo info) ||
                        info.Bits <= 0 ||
                        info.Bits > 64)
                    {
                        continue;
                    }

                    int register = RegisterModel.InputRegister(index);
                    if (register < 0)
                    {
                        continue;
                    }

                    parsedParameters.Add(new RoutineParameter(
                        parameter.Name.Text,
                        info,
                        register));
                }
            }

            parameters = parsedParameters;
        }

        var labels = new List<LocalLabel>();
        var seenLabels = new HashSet<string>(StringComparer.Ordinal);
        if (semanticRoutine is not null)
        {
            foreach (LabelSymbol label in snapshot.SemanticResult!.Symbols.LabelsOf(semanticRoutine).Values)
            {
                if (seenLabels.Add(label.Name))
                {
                    labels.Add(new LocalLabel(label.Name, label.Declaration.Span.Start));
                }
            }
        }

        foreach (StatementSyntax statement in definition.Body)
        {
            if (statement is LabelStatementSyntax label && seenLabels.Add(label.Label.Text))
            {
                labels.Add(new LocalLabel(label.Label.Text, label.Label.Span.Start));
            }
        }

        bool isInBody = definition.Run?.Body is { } runBody &&
            runBody.Span.Start <= offset && offset < runBody.Span.End;

        return new RoutineScope(definition, semanticRoutine, parameters, labels, isInBody);
    }

    private static bool IsInsideNonCodeLiteral(DocumentSnapshot snapshot, int offset)
    {
        foreach (Token token in snapshot.LexResult.Tokens)
        {
            if (token.Kind == TokenKind.Integer &&
                offset >= token.Span.Start &&
                offset <= token.Span.End)
            {
                return true;
            }
        }

        foreach (CommentTrivia comment in snapshot.LexResult.Comments)
        {
            bool atLineCommentEnd = !comment.IsBlock && offset == comment.Span.End;
            if (offset >= comment.Span.Start &&
                (offset < comment.Span.End || atLineCommentEnd))
            {
                return true;
            }
        }

        foreach (Token token in snapshot.LexResult.Tokens)
        {
            if (token.Kind != TokenKind.String ||
                offset < token.Span.Start ||
                offset > token.Span.End)
            {
                continue;
            }

            // Una cadena terminada ocupa también sus dos límites: insertar
            // antes o después de ella dentro del mismo argumento produce una
            // expresión concatenada inválida.
            return true;
        }

        return false;
    }

    private static PrefixInfo GetPrefix(string text, IReadOnlyList<Token> tokens, int offset)
    {
        foreach (Token token in tokens)
        {
            if (!IsWordToken(token.Kind))
            {
                continue;
            }

            if (token.Span.Start <= offset && offset < token.Span.End)
            {
                string partial = token.Text[..Math.Clamp(offset - token.Span.Start, 0, token.Text.Length)];
                return new PrefixInfo(partial, token.Span.Start, offset);
            }

            if (token.Span.End == offset)
            {
                return new PrefixInfo(token.Text, token.Span.Start, offset);
            }
        }

        if (offset > 0 && text[offset - 1] == '@')
        {
            return new PrefixInfo("@", offset - 1, offset);
        }

        return new PrefixInfo(string.Empty, offset, offset);
    }

    private static bool IsLabelDeclarationPosition(string text, PrefixInfo prefix)
    {
        int lineStart = prefix.StartOffset;
        while (lineStart > 0 && text[lineStart - 1] is not ('\r' or '\n'))
        {
            lineStart--;
        }

        for (int index = lineStart; index < prefix.StartOffset; index++)
        {
            if (!char.IsWhiteSpace(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsPortBracket(IReadOnlyList<Token> tokens, int openerIndex) =>
        openerIndex > 0 && tokens[openerIndex - 1].Kind == TokenKind.Port;

    private static bool IsWordToken(TokenKind kind) => kind is
        TokenKind.Identifier
        or TokenKind.Label
        or TokenKind.Magnitude
        or TokenKind.DefaultValue
        or TokenKind.If
        or TokenKind.Not
        or TokenKind.And
        or TokenKind.Or
        or TokenKind.Equal
        or TokenKind.Unequal
        or TokenKind.Port;

    private static int GetBraceDepth(IReadOnlyList<Token> tokens, int offset)
    {
        int depth = 0;
        foreach (Token token in tokens)
        {
            if (token.Span.Start >= offset || token.Kind == TokenKind.EndOfFile)
            {
                break;
            }

            if (token.Kind == TokenKind.OpenBrace)
            {
                depth++;
            }
            else if (token.Kind == TokenKind.CloseBrace)
            {
                depth = Math.Max(0, depth - 1);
            }
        }

        return depth;
    }

    private static bool HasColonBetween(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        int offset)
    {
        for (int index = openerIndex + 1; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Span.Start >= offset)
            {
                return false;
            }

            if (token.Kind == TokenKind.Colon)
            {
                return true;
            }

            if (token.Kind == TokenKind.CloseAngle)
            {
                return false;
            }
        }

        return false;
    }

    private static MagnitudeUnitKind GetMagnitudeUnitKind(
        IReadOnlyList<Token> tokens,
        int openerIndex)
    {
        if (openerIndex <= 0 || !IsIdentifierToken(tokens[openerIndex - 1].Kind))
        {
            return MagnitudeUnitKind.Any;
        }

        string owner = tokens[openerIndex - 1].Text;
        if (!string.Equals(owner, "define", StringComparison.Ordinal) ||
            openerIndex < 3 ||
            tokens[openerIndex - 2].Kind != TokenKind.Dot ||
            !IsIdentifierToken(tokens[openerIndex - 3].Kind) ||
            !string.Equals(tokens[openerIndex - 3].Text, "dt", StringComparison.Ordinal))
        {
            return MagnitudeUnitKind.Any;
        }

        // La capacidad de un símbolo de `.data` es siempre byte:N.
        return MagnitudeUnitKind.Byte;
    }

    private static List<DelimiterFrame> BuildDelimiterStack(IReadOnlyList<Token> tokens, int offset)
    {
        var stack = new List<DelimiterFrame>();
        for (int index = 0; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Span.Start >= offset || token.Kind == TokenKind.EndOfFile)
            {
                break;
            }

            switch (token.Kind)
            {
                case TokenKind.OpenParen:
                case TokenKind.OpenBracket:
                case TokenKind.OpenBrace:
                case TokenKind.OpenAngle:
                    stack.Add(new DelimiterFrame(token.Kind, index));
                    break;
                case TokenKind.CloseParen:
                case TokenKind.CloseBracket:
                case TokenKind.CloseBrace:
                case TokenKind.CloseAngle:
                    if (stack.Count > 0)
                    {
                        stack.RemoveAt(stack.Count - 1);
                    }
                    break;
            }
        }

        return stack;
    }

    private static int? FindMemberDot(
        string text,
        IReadOnlyList<Token> tokens,
        IReadOnlyList<CommentTrivia> comments,
        PrefixInfo prefix,
        int offset)
    {
        int boundary = prefix.StartOffset;
        for (int index = tokens.Count - 1; index >= 0; index--)
        {
            Token token = tokens[index];
            if (token.Kind != TokenKind.Dot || token.Span.End > boundary)
            {
                continue;
            }

            int gapStart = token.Span.End;
            int gapEnd = Math.Min(boundary, offset);
            if (!IsTriviaOnly(text, gapStart, gapEnd, comments))
            {
                return null;
            }

            return index;
        }

        return null;
    }

    private static bool IsTriviaOnly(
        string text,
        int start,
        int end,
        IReadOnlyList<CommentTrivia> comments)
    {
        for (int position = start; position < end; position++)
        {
            if (char.IsWhiteSpace(text[position]))
            {
                continue;
            }

            bool inComment = comments.Any(comment =>
                comment.Span.Start <= position && position < comment.Span.End);
            if (!inComment)
            {
                return false;
            }
        }

        return true;
    }

    private static ReceiverPath? GetReceiverPath(IReadOnlyList<Token> tokens, int dotIndex) =>
        ParseReceiverPath(tokens, dotIndex, 0);

    private static ReceiverPath? ParseReceiverPath(
        IReadOnlyList<Token> tokens,
        int dotIndex,
        int depth)
    {
        if (depth > 16 || dotIndex <= 0)
        {
            return null;
        }

        int index = dotIndex - 1;
        if (index < 0)
        {
            return null;
        }

        Token token = tokens[index];
        if (TryParseGprSliceReceiver(tokens, index, out ReceiverPath? slice))
        {
            return slice;
        }

        if (IsIdentifierToken(token.Kind))
        {
            if (index > 0 && tokens[index - 1].Kind == TokenKind.Dot)
            {
                ReceiverPath? basePath = ParseReceiverPath(tokens, index - 1, depth + 1);
                return basePath?.Append(token.Text);
            }

            return new ReceiverPath(token.Text, Array.Empty<string>());
        }

        if (token.Kind == TokenKind.CloseBracket)
        {
            return ParseMemoryOrPortReceiver(tokens, index);
        }

        if (token.Kind != TokenKind.CloseParen)
        {
            return null;
        }

        int opener = FindMatchingOpener(tokens, index, TokenKind.OpenParen, TokenKind.CloseParen);
        if (opener < 0)
        {
            return null;
        }

        if (TryParseRegisterPair(tokens, opener, index, out ReceiverPath? pair))
        {
            return pair;
        }

        if (opener <= 0 || !IsIdentifierToken(tokens[opener - 1].Kind))
        {
            return null;
        }

        int methodDot = opener - 2;
        if (methodDot < 0 || tokens[methodDot].Kind != TokenKind.Dot)
        {
            return null;
        }

        ReceiverPath? callBase = ParseReceiverPath(tokens, methodDot, depth + 1);
        return callBase?.Append(tokens[opener - 1].Text);
    }

    private static bool TryParseGprSliceReceiver(
        IReadOnlyList<Token> tokens,
        int endIndex,
        out ReceiverPath? pair)
    {
        pair = null;
        if (tokens[endIndex].Kind != TokenKind.Integer)
        {
            return false;
        }

        if (endIndex >= 4 &&
            tokens[endIndex - 1].Kind == TokenKind.DotDot &&
            tokens[endIndex - 2].Kind == TokenKind.Integer &&
            tokens[endIndex - 3].Kind == TokenKind.Colon &&
            IsIdentifierToken(tokens[endIndex - 4].Kind) &&
            RegisterModel.TryGetGprIndex(tokens[endIndex - 4].Text, out _))
        {
            string suffix = ":" + tokens[endIndex - 2].Text + ".." + tokens[endIndex].Text;
            pair = new ReceiverPath(
                tokens[endIndex - 4].Text,
                new[] { suffix });
            return true;
        }

        if (endIndex >= 2 &&
            tokens[endIndex - 1].Kind == TokenKind.Colon &&
            IsIdentifierToken(tokens[endIndex - 2].Kind) &&
            RegisterModel.TryGetGprIndex(tokens[endIndex - 2].Text, out _))
        {
            string suffix = ":" + tokens[endIndex].Text;
            pair = new ReceiverPath(
                tokens[endIndex - 2].Text,
                new[] { suffix });
            return true;
        }

        return false;
    }

    private static ReceiverPath? ParseMemoryOrPortReceiver(
        IReadOnlyList<Token> tokens,
        int closerIndex)
    {
        int opener = FindMatchingOpener(
            tokens,
            closerIndex,
            TokenKind.OpenBracket,
            TokenKind.CloseBracket);
        if (opener < 0)
        {
            return null;
        }

        if (opener > 0 && tokens[opener - 1].Kind == TokenKind.Port)
        {
            return TryParsePortAddress(tokens, opener, closerIndex)
                ? new ReceiverPath(
                    "port",
                    Array.Empty<string>(),
                    ReceiverShape.Port,
                    Bits: 16)
                : null;
        }

        bool hasExplicitCapacity = TryGetMemoryCapacity(
            tokens,
            opener,
            out int? capacityBits);
        string? addressBase = FindMemoryAddressBase(tokens, opener, closerIndex);

        return new ReceiverPath(
            string.Empty,
            Array.Empty<string>(),
            ReceiverShape.Memory,
            capacityBits,
            hasExplicitCapacity,
            addressBase);
    }

    private static bool TryGetMemoryCapacity(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        out int? bits)
    {
        bits = null;
        if (openerIndex < 3 ||
            tokens[openerIndex - 1].Kind != TokenKind.Integer ||
            tokens[openerIndex - 2].Kind != TokenKind.Colon ||
            tokens[openerIndex - 3].Kind != TokenKind.Magnitude)
        {
            return false;
        }

        Token unit = tokens[openerIndex - 3];
        Token size = tokens[openerIndex - 1];
        var span = new CoreTextSpan(
            unit.Span.Start,
            size.Span.End - unit.Span.Start);
        var syntax = new MagnitudeSyntax(unit, size, span);
        if (!MagnitudeInfo.TryCreate(syntax, out MagnitudeInfo info) ||
            !info.IsByte ||
            info.Bits > int.MaxValue)
        {
            return false;
        }

        bits = checked((int)info.Bits);
        return true;
    }

    private static bool TryParsePortAddress(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        int closerIndex)
    {
        int count = closerIndex - openerIndex - 1;
        if (count == 1)
        {
            Token token = tokens[openerIndex + 1];
            return token.Kind == TokenKind.Integer &&
                token.IntegerValue is >= 0 and <= 0xFFFF;
        }

        return count == 3 &&
            tokens[openerIndex + 1].Kind == TokenKind.Identifier &&
            tokens[openerIndex + 1].Text == "gpr2" &&
            tokens[openerIndex + 2].Kind == TokenKind.Colon &&
            tokens[openerIndex + 3].Kind == TokenKind.Integer &&
            tokens[openerIndex + 3].IntegerValue == 16;
    }

    private static string? FindMemoryAddressBase(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        int closerIndex)
    {
        for (int index = openerIndex + 1; index < closerIndex; index++)
        {
            Token token = tokens[index];
            if (IsIdentifierToken(token.Kind))
            {
                return token.Text;
            }
        }

        return null;
    }

    private static bool TryParseRegisterPair(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        int closerIndex,
        out ReceiverPath? pair)
    {
        pair = null;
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
            !IsIdentifierToken(tokens[semicolon - 1].Kind) ||
            !IsIdentifierToken(tokens[semicolon + 1].Kind))
        {
            return false;
        }

        // El segundo elemento puede ser un miembro de efecto (gpr1.decrement);
        // se captura junto al registro para reconocer la tupla de flowLoop.
        string low = tokens[semicolon + 1].Text;
        if (semicolon + 3 < closerIndex &&
            tokens[semicolon + 2].Kind == TokenKind.Dot &&
            IsIdentifierToken(tokens[semicolon + 3].Kind))
        {
            low += "." + tokens[semicolon + 3].Text;
        }

        pair = new ReceiverPath(
            tokens[semicolon - 1].Text,
            new[] { low },
            ReceiverShape.Pair,
            Bits: 128);
        return true;
    }

    private static int FindMatchingOpener(
        IReadOnlyList<Token> tokens,
        int closerIndex,
        TokenKind openerKind,
        TokenKind closerKind)
    {
        int depth = 0;
        for (int index = closerIndex; index >= 0; index--)
        {
            Token token = tokens[index];
            if (token.Kind == closerKind)
            {
                depth++;
            }
            else if (token.Kind == openerKind)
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

    private static bool IsIdentifierToken(TokenKind kind) => kind is
        TokenKind.Identifier
        or TokenKind.Magnitude
        or TokenKind.DefaultValue
        or TokenKind.If
        or TokenKind.Not
        or TokenKind.And
        or TokenKind.Or
        or TokenKind.Equal
        or TokenKind.Unequal
        or TokenKind.Port;

    private static bool IsTopLevelDot(IReadOnlyList<Token> tokens, int dotIndex)
    {
        int parentheses = 0;
        int brackets = 0;
        int braces = 0;
        int angles = 0;

        for (int index = 0; index < dotIndex; index++)
        {
            switch (tokens[index].Kind)
            {
                case TokenKind.OpenParen: parentheses++; break;
                case TokenKind.CloseParen: parentheses--; break;
                case TokenKind.OpenBracket: brackets++; break;
                case TokenKind.CloseBracket: brackets--; break;
                case TokenKind.OpenBrace: braces++; break;
                case TokenKind.CloseBrace: braces--; break;
                case TokenKind.OpenAngle: angles++; break;
                case TokenKind.CloseAngle: angles--; break;
            }
        }

        if (parentheses != 0 || brackets != 0 || braces != 0 || angles != 0)
        {
            return false;
        }

        // El primer constructor sigue al nombre del programa. Los siguientes
        // encadenan después de la llamada cerrada de la sección anterior.
        if (dotIndex > 0 && tokens[dotIndex - 1].Kind == TokenKind.CloseParen)
        {
            return true;
        }

        return dotIndex == 1 && IsIdentifierToken(tokens[0].Kind);
    }

    private static SectionInfo GetSectionInfo(IReadOnlyList<Token> tokens, int offset)
    {
        var section = SectionInfo.None;
        int parentheses = 0;
        int brackets = 0;
        int braces = 0;
        int angles = 0;

        for (int index = 0; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Span.Start >= offset || token.Kind == TokenKind.EndOfFile)
            {
                break;
            }

            if (token.Kind == TokenKind.Dot &&
                parentheses == 0 && brackets == 0 && braces == 0 && angles == 0 &&
                index + 1 < tokens.Count && tokens[index + 1].Span.Start < offset)
            {
                string name = tokens[index + 1].Text;
                if (name is "data" or "execute" or "initialize")
                {
                    section = new SectionInfo(
                        name == "data" ? SectionKind.Data :
                        name == "execute" ? SectionKind.Execute : SectionKind.Initialize);
                }
            }

            switch (token.Kind)
            {
                case TokenKind.OpenParen: parentheses++; break;
                case TokenKind.CloseParen: parentheses--; break;
                case TokenKind.OpenBracket: brackets++; break;
                case TokenKind.CloseBracket: brackets--; break;
                case TokenKind.OpenBrace: braces++; break;
                case TokenKind.CloseBrace: braces--; break;
                case TokenKind.OpenAngle: angles++; break;
                case TokenKind.CloseAngle: angles--; break;
            }
        }

        return section;
    }

    private static string? GetMethodName(IReadOnlyList<Token> tokens, int openerIndex)
    {
        int methodIndex = GetMethodNameIndex(tokens, openerIndex);
        return methodIndex >= 0 ? tokens[methodIndex].Text : null;
    }

    private static bool HasFlowContractStart(
        IReadOnlyList<Token> tokens,
        int openerIndex,
        int offset)
    {
        for (int index = openerIndex + 1; index < tokens.Count; index++)
        {
            Token token = tokens[index];
            if (token.Span.Start >= offset)
            {
                return false;
            }

            if (token.Kind == TokenKind.Arrow &&
                index > openerIndex + 1 &&
                IsIdentifierToken(tokens[index - 1].Kind) &&
                string.Equals(tokens[index - 1].Text, "c", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static ReceiverPath? GetMethodReceiver(IReadOnlyList<Token> tokens, int openerIndex)
    {
        int methodIndex = GetMethodNameIndex(tokens, openerIndex);
        if (methodIndex < 2 ||
            tokens[methodIndex - 1].Kind != TokenKind.Dot)
        {
            return null;
        }

        // En una cadena fluida el método puede seguir a otra llamada:
        // `c.target(sumar).inputs(...)`. El parser de receptor conserva la
        // secuencia `c.target` sin confundir el argumento `sumar` con un
        // miembro adicional.
        return GetReceiverPath(tokens, methodIndex - 1);
    }

    private static int GetMethodNameIndex(IReadOnlyList<Token> tokens, int openerIndex)
    {
        if (openerIndex <= 0)
        {
            return -1;
        }

        int methodIndex = openerIndex - 1;
        if (IsIdentifierToken(tokens[methodIndex].Kind))
        {
            return methodIndex;
        }

        // Los constructores de datos aceptan una magnitud genérica:
        // `dt.define<byte:8>(...)`.
        if (tokens[methodIndex].Kind != TokenKind.CloseAngle)
        {
            return -1;
        }

        int angleOpener = FindMatchingOpener(
            tokens,
            methodIndex,
            TokenKind.OpenAngle,
            TokenKind.CloseAngle);
        if (angleOpener <= 0 ||
            !IsIdentifierToken(tokens[angleOpener - 1].Kind))
        {
            return -1;
        }

        return angleOpener - 1;
    }

    private static bool TryGetReceiverShape(
        ReceiverPath path,
        RoutineScope scope,
        out ReceiverShape shape)
    {
        if (path.Shape is ReceiverShape.Memory or ReceiverShape.Port)
        {
            shape = path.Shape;
            return true;
        }

        if (path.Shape == ReceiverShape.Pair)
        {
            shape = ReceiverShape.Pair;
            return IsCanonicalPair(path) || IsFlowLoopPair(path);
        }

        string receiver = path.Base;
        if (LanguageCatalog.Gprs.Any(gpr =>
                string.Equals(gpr.Name, receiver, StringComparison.Ordinal)))
        {
            shape = ReceiverShape.Register;
            return path.Members.Count == 0 ||
                (path.Members.Count == 1 &&
                    IsValidGprView(receiver, path.Members[0]));
        }

        if (scope.Parameters.Any(parameter =>
                string.Equals(parameter.Name, receiver, StringComparison.Ordinal)))
        {
            shape = ReceiverShape.Register;
            return path.Members.Count == 0;
        }

        switch (receiver)
        {
            case "frf":
                shape = ReceiverShape.Frf;
                return path.Members.Count == 0;
            case "ipr":
                shape = ReceiverShape.Ipr;
                return path.Members.Count == 0;
            case "Stack":
                shape = ReceiverShape.Stack;
                return path.Members.Count == 0;
            case "cpu":
                shape = ReceiverShape.Cpu;
                return path.Members.Count == 0;
            default:
                shape = ReceiverShape.None;
                return false;
        }
    }

    private static bool IsFullGprName(string name) =>
        RegisterModel.TryGetGprIndex(name, out int index) &&
        index >= 0 &&
        index < LanguageCatalog.Gprs.Count;

    private static bool IsCanonicalPair(ReceiverPath path) =>
        path.Members.Count == 1 &&
        IsFullGprName(path.Base) &&
        IsFullGprName(path.Members[0]) &&
        path.Base == "gpr2" &&
        path.Members[0] == "gpr0";

    private static bool IsPairVerbAllowed(ReceiverPath path, string method)
    {
        if (IsCanonicalPair(path))
        {
            return method is "multiply" or "divide";
        }

        return IsFlowLoopPair(path) && method == "flowLoop";
    }

    /// <summary>
    /// Reconoce la tupla de efectos canónica de <c>flowLoop</c>:
    /// <c>(ipr; gpr1.decrement)</c>. La forma antigua <c>ipr.flowLoop(...)</c>
    /// no es un par y el compilador la rechaza con <c>FASM4001</c>.
    /// </summary>
    private static bool IsFlowLoopPair(ReceiverPath path) =>
        path.Shape == ReceiverShape.Pair &&
        path.Base == "ipr" &&
        path.Members.Count == 1 &&
        path.Members[0] == "gpr1.decrement";

    private static string? FindFlowTargetName(IReadOnlyList<Token> tokens, int beforeIndex)
    {
        int limit = Math.Min(beforeIndex - 1, tokens.Count - 1);
        int chainStart = -1;
        for (int index = limit; index >= 0; index--)
        {
            if (tokens[index].Kind == TokenKind.Arrow)
            {
                chainStart = index + 1;
                break;
            }
        }

        if (chainStart < 0 ||
            chainStart >= tokens.Count ||
            !IsIdentifierToken(tokens[chainStart].Kind) ||
            !string.Equals(tokens[chainStart].Text, "c", StringComparison.Ordinal))
        {
            return null;
        }

        for (int index = chainStart; index <= limit; index++)
        {
            Token token = tokens[index];
            if (!IsIdentifierToken(token.Kind) ||
                !string.Equals(token.Text, "target", StringComparison.Ordinal) ||
                index == 0 ||
                tokens[index - 1].Kind != TokenKind.Dot)
            {
                continue;
            }

            int argument = index + 1;
            if (argument < tokens.Count && tokens[argument].Kind == TokenKind.OpenParen)
            {
                argument++;
            }

            return argument < tokens.Count && IsIdentifierToken(tokens[argument].Kind)
                ? tokens[argument].Text
                : null;
        }

        return null;
    }

    private sealed record Candidate(
        string Label,
        CompletionItemKind Kind,
        string? Detail,
        MarkupContent? Documentation,
        string InsertText,
        string FilterText,
        string Category,
        string SortText,
        FluentItemMetadata Metadata);

    private sealed record PrefixInfo(string Text, int StartOffset, int EndOffset);

    private sealed record ReceiverPath(
        string Base,
        IReadOnlyList<string> Members,
        ReceiverShape Shape = ReceiverShape.None,
        int? Bits = null,
        bool HasExplicitCapacity = false,
        string? AddressBase = null)
    {
        public static ReceiverPath Empty { get; } = new(
            string.Empty,
            Array.Empty<string>());

        public ReceiverPath Append(string member) =>
            new(
                Base,
                Members.Append(member).ToArray(),
                Shape,
                Bits,
                HasExplicitCapacity,
                AddressBase);
    }

    private sealed record DelimiterFrame(TokenKind Kind, int TokenIndex);

    private sealed record LocalRoutine(
        string Name,
        int ParameterCount,
        bool HasReturn,
        IReadOnlyList<LocalRoutineParameter> Parameters,
        string? ReturnDisplay);

    private sealed record LocalRoutineParameter(int RegisterIndex, int Bits);

    private sealed record LocalLabel(string Name, int StartOffset);

    private sealed record SectionInfo(SectionKind Kind)
    {
        public static SectionInfo None { get; } = new(SectionKind.None);
    }

    private enum SectionKind
    {
        None,
        Data,
        Execute,
        Initialize,
    }

    private enum MagnitudeUnitKind
    {
        Any,
        Bit,
        Byte,
    }

    private sealed class RoutineScope
    {
        public static RoutineScope Empty { get; } = new(
            null,
            null,
            Array.Empty<RoutineParameter>(),
            Array.Empty<LocalLabel>(),
            false);

        public RoutineScope(
            RoutineDefinitionSyntax? definition,
            RoutineSymbol? semanticRoutine,
            IReadOnlyList<RoutineParameter> parameters,
            IReadOnlyList<LocalLabel> labels,
            bool isInBody)
        {
            Definition = definition;
            SemanticRoutine = semanticRoutine;
            Parameters = parameters;
            Labels = labels;
            IsInBody = isInBody;
        }

        public RoutineDefinitionSyntax? Definition { get; }
        public RoutineSymbol? SemanticRoutine { get; }
        public IReadOnlyList<RoutineParameter> Parameters { get; }
        public IReadOnlyList<LocalLabel> Labels { get; }
        public bool IsInBody { get; }
    }

    private enum CompletionKind
    {
        None,
        Root,
        Data,
        Execute,
        RoutinesBlock,
        RoutineDescriptor,
        RoutineBody,
        Member,
        Label,
        Memory,
        PortAddress,
        Magnitude,
        FlowCall,
        FlowContract,
        FlowTarget,
        FlowTargetLabel,
        FlowInputs,
        FlowOutput,
        Argument,
        PortIo,
    }

    private sealed record CompletionAnalysis
    {
        private CompletionAnalysis(
            CompletionKind kind,
            PrefixInfo prefix,
            RoutineScope scope,
            SectionInfo section,
            string contextLabel,
            string receiver,
            string receiverKind,
            string method,
            bool hasLeadingDot,
            ReceiverPath? receiverPath = null,
            string? targetName = null,
            MagnitudeUnitKind magnitudeKind = MagnitudeUnitKind.Any,
            bool hasExplicitCapacity = false,
            bool isLabelDeclaration = false,
            PortIoClause portIoClause = PortIoClause.AddressKeyword,
            int portIoOpener = -1)
        {
            Kind = kind;
            Prefix = prefix;
            Scope = scope;
            Section = section;
            ContextLabel = contextLabel;
            Receiver = receiver;
            ReceiverKind = receiverKind;
            Method = method;
            HasLeadingDot = hasLeadingDot;
            ReceiverPath = receiverPath ?? ReceiverPath.Empty;
            TargetName = targetName ?? string.Empty;
            MagnitudeKind = magnitudeKind;
            HasExplicitCapacity = hasExplicitCapacity;
            IsLabelDeclaration = isLabelDeclaration;
            PortIoClause = portIoClause;
            PortIoOpener = portIoOpener;
        }

        public CompletionKind Kind { get; }
        public PrefixInfo Prefix { get; }
        public RoutineScope Scope { get; }
        public SectionInfo Section { get; }
        public string ContextLabel { get; }
        public string Receiver { get; }
        public string ReceiverKind { get; }
        public string Method { get; }
        public bool HasLeadingDot { get; }
        public ReceiverPath ReceiverPath { get; }
        public string TargetName { get; }
        public MagnitudeUnitKind MagnitudeKind { get; }
        public bool HasExplicitCapacity { get; }
        public bool IsLabelDeclaration { get; }
        public PortIoClause PortIoClause { get; }
        public int PortIoOpener { get; }
        public string PrefixText => Prefix.Text;
        public int ReplaceStart => Prefix.StartOffset;
        public int ReplaceEnd => Prefix.EndOffset;

        public static CompletionAnalysis None { get; } = new(
            CompletionKind.None,
            new PrefixInfo(string.Empty, 0, 0),
            RoutineScope.Empty,
            SectionInfo.None,
            "Sin sugerencias",
            string.Empty,
            string.Empty,
            string.Empty,
            false);

        public static CompletionAnalysis Root(
            PrefixInfo prefix,
            RoutineScope scope,
            SectionInfo section,
            bool hasLeadingDot,
            string contextLabel) => new(
                CompletionKind.Root,
                prefix,
                scope,
                section,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                hasLeadingDot);

        public static CompletionAnalysis Data(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.Data,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis Execute(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.Execute,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis RoutinesBlock(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.RoutinesBlock,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis RoutineDescriptor(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.RoutineDescriptor,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis RoutineBody(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.RoutineBody,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis Member(
            PrefixInfo prefix,
            RoutineScope scope,
            string receiver,
            string receiverKind,
            string contextLabel,
            SectionInfo section,
            ReceiverPath? receiverPath = null,
            string? targetName = null) => new(
                CompletionKind.Member,
                prefix,
                scope,
                section,
                contextLabel,
                receiver,
                receiverKind,
                string.Empty,
                false,
                receiverPath,
                targetName);

        public static CompletionAnalysis Label(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel,
            bool isDeclaration = false) => new(
                CompletionKind.Label,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false,
                isLabelDeclaration: isDeclaration);

        public static CompletionAnalysis Memory(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel,
            bool hasExplicitCapacity = false) => new(
                CompletionKind.Memory,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false,
                hasExplicitCapacity: hasExplicitCapacity);

        public static CompletionAnalysis PortAddress(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.PortAddress,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis Magnitude(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel,
            MagnitudeUnitKind magnitudeKind = MagnitudeUnitKind.Any) => new(
                CompletionKind.Magnitude,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false,
                magnitudeKind: magnitudeKind);

        public static CompletionAnalysis FlowCall(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.FlowCall,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis FlowContract(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.FlowContract,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis FlowTarget(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.FlowTarget,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis FlowTargetLabel(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel) => new(
                CompletionKind.FlowTargetLabel,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis FlowInputs(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel,
            string? targetName) => new(
                CompletionKind.FlowInputs,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                targetName ?? string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis FlowOutput(
            PrefixInfo prefix,
            RoutineScope scope,
            string contextLabel,
            string? targetName) => new(
                CompletionKind.FlowOutput,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                targetName ?? string.Empty,
                string.Empty,
                string.Empty,
                false);

        public static CompletionAnalysis Argument(
            PrefixInfo prefix,
            RoutineScope scope,
            string receiver,
            string method,
            string contextLabel,
            ReceiverPath? receiverPath = null) => new(
                CompletionKind.Argument,
                prefix,
                scope,
                SectionInfo.None,
                contextLabel,
                receiver,
                string.Empty,
                method,
                false,
                receiverPath);

        public static CompletionAnalysis PortIo(
            PrefixInfo prefix,
            RoutineScope scope,
            SectionInfo section,
            string method,
            PortIoClause clause,
            int openerIndex,
            string contextLabel) => new(
                CompletionKind.PortIo,
                prefix,
                scope,
                section,
                contextLabel,
                "port",
                "port",
                method,
                false,
                portIoClause: clause,
                portIoOpener: openerIndex);
    }
}
