using FluentASM.Core.Diagnostics;

namespace FluentASM.Core.Syntax.Ast;

/// <summary>Expresión u operando de FluentASM.</summary>
public abstract record ExpressionSyntax(TextSpan Span) : SyntaxNode(Span);

/// <summary>Identificador de usuario, registro, unidad o miembro.</summary>
public sealed record IdentifierExpressionSyntax(
    Token Identifier) : ExpressionSyntax(Identifier.Span);

/// <summary>Literal entero decimal, hexadecimal o binario.</summary>
public sealed record IntegerLiteralSyntax(
    Token Literal) : ExpressionSyntax(Literal.Span)
{
    /// <summary>Valor entero ya interpretado por el lexer.</summary>
    public long Value => Literal.IntegerValue;
}

/// <summary>Literal de cadena ya decodificado por el lexer.</summary>
public sealed record StringLiteralSyntax(
    Token Literal) : ExpressionSyntax(Literal.Span)
{
    /// <summary>Contenido de la cadena sin comillas y con los escapes resueltos.</summary>
    public string Value => Literal.StringValue ?? string.Empty;
}

/// <summary>Estado base limpio <c>defaultValue</c>.</summary>
public sealed record DefaultValueSyntax(
    Token Keyword) : ExpressionSyntax(Keyword.Span);

/// <summary>Palabra contextual <c>not</c> usada como argumento (por ejemplo <c>frf.carry(not)</c>).</summary>
public sealed record NotValueSyntax(
    Token Keyword) : ExpressionSyntax(Keyword.Span);

/// <summary>Referencia a una etiqueta local <c>@nombre</c>.</summary>
public sealed record LabelReferenceSyntax(
    Token Label) : ExpressionSyntax(Label.Span);

/// <summary>Magnitud física <c>bit:N</c> o <c>byte:N</c> (y sus múltiplos).</summary>
public sealed record MagnitudeSyntax(
    Token Unit,
    Token Size,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Porción de bits de un registro de propósito general, por ejemplo <c>gpr0:32</c> o <c>gpr0:8..15</c>.</summary>
public sealed record RegisterSliceSyntax(
    Token Register,
    Token Start,
    Token? End,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Acceso a miembro semántico, por ejemplo <c>frf.zero</c> o <c>ipr.current</c>.</summary>
public sealed record MemberAccessSyntax(
    ExpressionSyntax Receiver,
    Token Member,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Operando de memoria <c>[simbolo]</c> o <c>byte:N [base + indice*escala +/- disp]</c>.</summary>
public sealed record MemoryOperandSyntax(
    MagnitudeSyntax? Capacity,
    AddressExpressionSyntax Address,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Espacio de puertos hardware con la sintaxis retirada <c>Port[...]</c>.</summary>
public sealed record PortOperandSyntax(
    Token PortKeyword,
    ExpressionSyntax Address,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Puerto hardware del catálogo fijo, por ejemplo <c>port.com1</c>.</summary>
public sealed record NamedPortSyntax(
    Token PortKeyword,
    Token Name,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>
/// Lectura de datos con tamaño explícito <c>byte:N</c> sobre un símbolo, por
/// ejemplo <c>byte:1 signos:0.value</c> o <c>byte:2 signos:0..1.value</c>.
/// </summary>
public sealed record SizedAccessSyntax(
    MagnitudeSyntax Capacity,
    ExpressionSyntax Source,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Par de registros de propósito general <c>(gpr2;gpr0)</c>.</summary>
public sealed record RegisterPairSyntax(
    ExpressionSyntax High,
    ExpressionSyntax Low,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Tupla de efectos receptora, por ejemplo los efectos sobre banderas de <c>test</c>.</summary>
public sealed record EffectTupleSyntax(
    IReadOnlyList<ExpressionSyntax> Members,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Llamada contextual dentro de una tupla, como <c>frf.carry(0)</c>.</summary>
public sealed record MemberInvocationSyntax(
    ExpressionSyntax Target,
    IReadOnlyList<ExpressionSyntax> Arguments,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>Argumento condicionado <c>fuente if condicion</c>.</summary>
public sealed record ConditionalExpressionSyntax(
    ExpressionSyntax Value,
    ConditionSyntax Condition,
    TextSpan Span) : ExpressionSyntax(Span);

/// <summary>
/// Expresión de relleno que conserva el árbol parcial cuando el texto no es recuperable.
/// </summary>
public sealed record ErrorExpressionSyntax(
    string Message,
    TextSpan Span) : ExpressionSyntax(Span);


