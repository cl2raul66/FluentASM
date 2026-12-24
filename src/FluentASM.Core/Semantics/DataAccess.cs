using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Semantics;

/// <summary>Miembro accesible de un símbolo declarado en <c>.data</c>.</summary>
internal enum DataSymbolMember
{
    /// <summary>Contenido del símbolo (<c>.value</c>), con o sin posición.</summary>
    Value,

    /// <summary>Dirección del símbolo (<c>.address</c>).</summary>
    Address,

    /// <summary>Capacidad declarada en bytes (<c>.value.length</c>).</summary>
    ValueLength,
}

/// <summary>Acceso sintáctico reconocido sobre un símbolo de <c>.data</c>.</summary>
internal readonly record struct DataMemberAccess(
    DataSymbol Symbol,
    DataSymbolMember Member,
    bool Positioned,
    long Start,
    long RangeBytes,
    Token PositionStart,
    Token? PositionEnd,
    Token MemberToken);

/// <summary>Fuente de datos resuelta, posiblemente dimensionada con <c>byte:N</c>.</summary>
internal readonly record struct DataValueSource(
    DataSymbol Symbol,
    bool Positioned,
    long Start,
    long RangeBytes,
    bool HasExplicitSize,
    long SizeBytes);

/// <summary>
/// Reconoce las formas de acceso a símbolos de <c>.data</c>:
/// <c>.value</c>, <c>.address</c>, <c>.value.length</c> y las posiciones
/// <c>símbolo:pos.value</c> / <c>símbolo:a..b.value</c>. No valida rangos; eso
/// lo hacen los validadores semánticos para emitir diagnósticos posicionados.
/// </summary>
internal static class DataAccess
{
    public static bool TryResolveMember(
        ExpressionSyntax expression,
        SymbolTable symbols,
        out DataMemberAccess access)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(symbols);

        switch (expression)
        {
            case MemberAccessSyntax
            {
                Receiver: IdentifierExpressionSyntax baseIdentifier,
                Member.Text: "address",
            } member
                when symbols.TryGetData(baseIdentifier.Identifier.Text, out var addressData):
                access = new DataMemberAccess(
                    addressData,
                    DataSymbolMember.Address,
                    Positioned: false,
                    Start: 0,
                    RangeBytes: addressData.ByteSize,
                    PositionStart: baseIdentifier.Identifier,
                    PositionEnd: null,
                    member.Member);
                return true;

            case MemberAccessSyntax
            {
                Receiver: IdentifierExpressionSyntax baseIdentifier,
                Member.Text: "value",
            } member
                when symbols.TryGetData(baseIdentifier.Identifier.Text, out var valueData):
                access = new DataMemberAccess(
                    valueData,
                    DataSymbolMember.Value,
                    Positioned: false,
                    Start: 0,
                    RangeBytes: valueData.ByteSize,
                    PositionStart: baseIdentifier.Identifier,
                    PositionEnd: null,
                    member.Member);
                return true;

            case MemberAccessSyntax
            {
                Receiver: RegisterSliceSyntax slice,
                Member.Text: "value",
            } member
                when symbols.TryGetData(slice.Register.Text, out var positionedData):
                var start = slice.Start.IntegerValue;
                var range = slice.End is null
                    ? 1
                    : slice.End.IntegerValue - start + 1;
                access = new DataMemberAccess(
                    positionedData,
                    DataSymbolMember.Value,
                    Positioned: true,
                    start,
                    range,
                    slice.Start,
                    slice.End,
                    member.Member);
                return true;

            case MemberAccessSyntax
            {
                Receiver: MemberAccessSyntax
                {
                    Receiver: IdentifierExpressionSyntax baseIdentifier,
                    Member.Text: "value",
                },
                Member.Text: "length",
            } member
                when symbols.TryGetData(baseIdentifier.Identifier.Text, out var lengthData):
                access = new DataMemberAccess(
                    lengthData,
                    DataSymbolMember.ValueLength,
                    Positioned: false,
                    Start: 0,
                    RangeBytes: lengthData.ByteSize,
                    PositionStart: baseIdentifier.Identifier,
                    PositionEnd: null,
                    member.Member);
                return true;

            default:
                access = default;
                return false;
        }
    }

    /// <summary>
    /// Reconoce una fuente <c>.value</c> (con posición opcional) y, si existe,
    /// desenvuelve el prefijo de tamaño explícito <c>byte:N</c>.
    /// </summary>
    public static bool TryResolveValueSource(
        ExpressionSyntax expression,
        SymbolTable symbols,
        out DataValueSource source)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(symbols);

        var inner = expression;
        var hasExplicitSize = false;
        long explicitBytes = 0;

        if (expression is SizedAccessSyntax sized)
        {
            if (!MagnitudeInfo.TryCreate(sized.Capacity, out var capacity)
                || !capacity.IsByte)
            {
                source = default;
                return false;
            }

            inner = sized.Source;
            hasExplicitSize = true;
            explicitBytes = capacity.Bytes;
        }

        if (!TryResolveMember(inner, symbols, out var access)
            || access.Member != DataSymbolMember.Value)
        {
            source = default;
            return false;
        }

        source = new DataValueSource(
            access.Symbol,
            access.Positioned,
            access.Start,
            access.RangeBytes,
            hasExplicitSize,
            hasExplicitSize ? explicitBytes : access.RangeBytes);
        return true;
    }

    public static bool TryResolveAddressSource(
        ExpressionSyntax expression,
        SymbolTable symbols,
        out DataSymbol symbol)
    {
        if (TryResolveMember(expression, symbols, out var access)
            && access.Member == DataSymbolMember.Address)
        {
            symbol = access.Symbol;
            return true;
        }

        symbol = null!;
        return false;
    }

    public static bool TryResolveLengthSource(
        ExpressionSyntax expression,
        SymbolTable symbols,
        out DataSymbol symbol)
    {
        if (TryResolveMember(expression, symbols, out var access)
            && access.Member == DataSymbolMember.ValueLength)
        {
            symbol = access.Symbol;
            return true;
        }

        symbol = null!;
        return false;
    }

    /// <summary>Indica si un tamaño en bytes puede codificarse como operando escalar x64.</summary>
    public static bool IsScalarBytes(long bytes) => bytes is 1 or 2 or 4 or 8;
}
