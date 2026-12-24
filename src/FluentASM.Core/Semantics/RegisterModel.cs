using FluentASM.Core.Syntax;
using FluentASM.Core.Syntax.Ast;

namespace FluentASM.Core.Semantics;

/// <summary>Unidad física referida por un receptor o una fuente.</summary>
public enum RegisterUnit
{
    /// <summary>El receptor no es una unidad física conocida.</summary>
    None,

    /// <summary>Registro de propósito general <c>gprN</c>.</summary>
    Gpr,

    /// <summary>Registro de banderas <c>frf</c>.</summary>
    Frf,

    /// <summary>Puntero de instrucción <c>ipr</c>.</summary>
    Ipr,

    /// <summary>Pila <c>Stack</c> (sobre <c>gpr4</c>).</summary>
    Stack,

    /// <summary>Unidad de control de la máquina <c>cpu</c>.</summary>
    Cpu,
}

/// <summary>Porción de bits aplicada sobre una unidad física.</summary>
public enum RegisterView
{
    /// <summary>Porción completa de 64 bits (<c>gprN</c> o <c>gprN:64</c>).</summary>
    Full,

    /// <summary>Porción de 32 bits bajos (<c>gprN:32</c>).</summary>
    Low32,

    /// <summary>Porción de 16 bits bajos (<c>gprN:16</c>).</summary>
    Low16,

    /// <summary>Porción de 8 bits bajos (<c>gprN:8</c>).</summary>
    Low8,

    /// <summary>Porción de bits 8–15 (<c>gprN:8..15</c>; solo <c>gpr0</c>–<c>gpr3</c>).</summary>
    High8,

    /// <summary>Miembro semántico de <c>frf</c> o <c>ipr</c> (por ejemplo <c>frf.zero</c>).</summary>
    Member,

    /// <summary>Porción desconocida; el validador la reporta como <c>FASM3014</c>.</summary>
    Invalid,
}

/// <summary>Referencia resuelta a una unidad física, su índice y su porción.</summary>
/// <param name="Unit">Unidad referida.</param>
/// <param name="Index">Índice de <c>gpr</c>; <c>-1</c> para las demás unidades.</param>
/// <param name="View">Porción aplicada.</param>
/// <param name="Member">Nombre del miembro cuando la porción es <see cref="RegisterView.Member"/>.</param>
/// <param name="Token">Token que describe la referencia, si se conoce.</param>
public readonly record struct RegisterReference(
    RegisterUnit Unit,
    int Index,
    RegisterView View,
    string? Member,
    Token? Token)
{
    /// <summary>Indica si la referencia corresponde a una unidad física.</summary>
    public bool IsValid => Unit != RegisterUnit.None;

    /// <summary>Indica si la referencia es un registro de propósito general.</summary>
    public bool IsGpr => Unit == RegisterUnit.Gpr;

    /// <summary>Ancho en bits de la porción referida.</summary>
    public int Bits => View switch
    {
        RegisterView.Low32 => 32,
        RegisterView.Low16 => 16,
        RegisterView.Low8 or RegisterView.High8 => 8,
        _ => 64,
    };

    /// <summary>Representación legible de la referencia.</summary>
    public string Display => Unit switch
    {
        RegisterUnit.Gpr => View switch
        {
            RegisterView.Full => $"gpr{Index}",
            RegisterView.Low32 => $"gpr{Index}:32",
            RegisterView.Low16 => $"gpr{Index}:16",
            RegisterView.Low8 => $"gpr{Index}:8",
            RegisterView.High8 => $"gpr{Index}:8..15",
            _ => $"gpr{Index}:<inválida>",
        },
        RegisterUnit.Frf => Member is null ? "frf" : $"frf.{Member}",
        RegisterUnit.Ipr => Member is null ? "ipr" : $"ipr.{Member}",
        RegisterUnit.Stack => "Stack",
        RegisterUnit.Cpu => "cpu",
        _ => "<desconocido>",
    };
}

/// <summary>
/// Modelo físico de registros de Fase 1: resuelve nombres canónicos, porciones y
/// nombres legacy prohibidos según <c>FLUENT_SYNTAX_X64.md</c> §2.
/// </summary>
public static class RegisterModel
{
    private static readonly int[] InputRegisters = [1, 2, 8, 9];

    public static readonly Dictionary<string, string> LegacyNames = CreateLegacyNames();

    /// <summary>Número máximo de parámetros de entrada admitidos en Fase 1.</summary>
    public static int MaxParameters => InputRegisters.Length;

    /// <summary>
    /// Registro físico asignado a la posición de parámetro indicada
    /// (<c>gpr1</c>, <c>gpr2</c>, <c>gpr8</c>, <c>gpr9</c>).
    /// </summary>
    /// <returns>Índice del registro o <c>-1</c> si se excede el máximo.</returns>
    public static int InputRegister(int parameterIndex) =>
        parameterIndex >= 0 && parameterIndex < InputRegisters.Length
            ? InputRegisters[parameterIndex]
            : -1;

    /// <summary>Intenta resolver una expresión como unidad física con su porción.</summary>
    public static bool TryResolve(ExpressionSyntax expression, out RegisterReference reference)
    {
        ArgumentNullException.ThrowIfNull(expression);

        switch (expression)
        {
            case IdentifierExpressionSyntax identifier:
                return TryResolveName(identifier.Identifier, out reference);

            case RegisterSliceSyntax slice:
                if (!TryResolveName(slice.Register, out var sliceBase)
                    || sliceBase.Unit != RegisterUnit.Gpr)
                {
                    reference = default;
                    return false;
                }

                var sliceView = TryParseView(slice.Start.Text, slice.End?.Text, out var parsedSlice)
                    ? parsedSlice
                    : RegisterView.Invalid;
                reference = sliceBase with { View = sliceView, Member = null, Token = slice.Register };
                return true;

            case MemberAccessSyntax member when member.Receiver is IdentifierExpressionSyntax baseIdentifier:
                if (!TryResolveName(baseIdentifier.Identifier, out var baseReference))
                {
                    reference = default;
                    return false;
                }

                if (baseReference.Unit == RegisterUnit.Gpr)
                {
                    // La sintaxis de porciones de gpr usa ':' (gpr0:32); un acceso
                    // con '.' sobre gpr conserva la referencia inválida para que el
                    // validador emita un diagnóstico educativo.
                    reference = baseReference with
                    {
                        View = RegisterView.Invalid,
                        Member = member.Member.Text,
                        Token = member.Member,
                    };
                    return true;
                }

                if (baseReference.Unit is RegisterUnit.Frf or RegisterUnit.Ipr)
                {
                    reference = baseReference with
                    {
                        View = RegisterView.Member,
                        Member = member.Member.Text,
                        Token = member.Member,
                    };
                    return true;
                }

                reference = default;
                return false;

            default:
                reference = default;
                return false;
        }
    }

    /// <summary>Intenta resolver un token como unidad física canónica.</summary>
    public static bool TryResolveName(Token token, out RegisterReference reference)
    {
        ArgumentNullException.ThrowIfNull(token);

        var text = token.Text;
        if (TryGetGprIndex(text, out var index))
        {
            reference = new RegisterReference(RegisterUnit.Gpr, index, RegisterView.Full, null, token);
            return true;
        }

        var unit = text switch
        {
            "frf" => RegisterUnit.Frf,
            "ipr" => RegisterUnit.Ipr,
            "Stack" => RegisterUnit.Stack,
            "cpu" => RegisterUnit.Cpu,
            _ => RegisterUnit.None,
        };

        reference = unit == RegisterUnit.None
            ? default
            : new RegisterReference(unit, -1, RegisterView.Full, null, token);
        return unit != RegisterUnit.None;
    }

    /// <summary>Interpreta una porción de <c>gprN</c> a partir de su inicio y fin opcionales.</summary>
    public static bool TryParseView(string? startText, string? endText, out RegisterView view)
    {
        view = RegisterView.Invalid;
        if (!int.TryParse(
                startText,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var start))
        {
            return false;
        }

        int? end = null;
        if (endText is not null)
        {
            if (!int.TryParse(
                    endText,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var endValue))
            {
                return false;
            }

            end = endValue;
        }

        view = end is { } last
            ? start == 8 && last == 15 ? RegisterView.High8 : RegisterView.Invalid
            : start switch
            {
                64 => RegisterView.Full,
                32 => RegisterView.Low32,
                16 => RegisterView.Low16,
                8 => RegisterView.Low8,
                _ => RegisterView.Invalid,
            };

        return view != RegisterView.Invalid;
    }

    /// <summary>Interpreta un nombre canónico <c>gprN</c> y obtiene su índice.</summary>
    public static bool TryGetGprIndex(string text, out int index) =>
        TryParseIndex(text, "gpr", out index);

    private static bool TryParseIndex(string text, string prefix, out int index)
    {
        index = -1;
        if (text.Length <= prefix.Length || !text.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var digits = text.AsSpan(prefix.Length);
        foreach (var character in digits)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }

        return int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out index);
    }

    /// <summary>
    /// Obtiene el nombre canónico sugerido para un nombre legacy prohibido
    /// (<c>Rax</c>, <c>Eax</c>, <c>Gpr0</c>, <c>RIP</c>, <c>Mov</c>, <c>Ret</c>, ...).
    /// </summary>
    public static bool TryGetLegacySuggestion(string text, out string suggestion)
    {
        if (LegacyNames.TryGetValue(text, out var canonical))
        {
            suggestion = canonical;
            return true;
        }

        if (TryParseIndex(text, "Gpr", out var gprIndex))
        {
            suggestion = $"gpr{gprIndex}";
            return true;
        }

        suggestion = string.Empty;
        return false;
    }

    private static Dictionary<string, string> CreateLegacyNames()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Rax"] = "gpr0",
            ["Eax"] = "gpr0:32",
            ["Ax"] = "gpr0:16",
            ["Al"] = "gpr0:8",
            ["Ah"] = "gpr0:8..15",
            ["Rbx"] = "gpr3",
            ["Ebx"] = "gpr3:32",
            ["Bx"] = "gpr3:16",
            ["Bl"] = "gpr3:8",
            ["Bh"] = "gpr3:8..15",
            ["Rcx"] = "gpr1",
            ["Ecx"] = "gpr1:32",
            ["Cx"] = "gpr1:16",
            ["Cl"] = "gpr1:8",
            ["Ch"] = "gpr1:8..15",
            ["Rdx"] = "gpr2",
            ["Edx"] = "gpr2:32",
            ["Dx"] = "gpr2:16",
            ["Dl"] = "gpr2:8",
            ["Dh"] = "gpr2:8..15",
            ["Rsi"] = "gpr6",
            ["Esi"] = "gpr6:32",
            ["Si"] = "gpr6:16",
            ["Sil"] = "gpr6:8",
            ["Rdi"] = "gpr7",
            ["Edi"] = "gpr7:32",
            ["Di"] = "gpr7:16",
            ["Dil"] = "gpr7:8",
            ["Rbp"] = "gpr5",
            ["Ebp"] = "gpr5:32",
            ["Bp"] = "gpr5:16",
            ["Bpl"] = "gpr5:8",
            ["Rsp"] = "gpr4",
            ["Esp"] = "gpr4:32",
            ["Sp"] = "gpr4:16",
            ["Spl"] = "gpr4:8",
            ["RIP"] = "ipr.current",
            ["Rip"] = "ipr.current",
            ["Ipr"] = "ipr",
            ["RFLAGS"] = "frf",
            ["Frf"] = "frf",
            ["rFlags"] = "frf",
            ["rflags"] = "frf",
            ["EFLAGS"] = "frf",
            ["Eflags"] = "frf",
            ["Mov"] = "copy",
            ["Movzx"] = "copy",
            ["copyUnsigned"] = "copy",
            ["Lea"] = "copy(símbolo.address)",
            ["Xchg"] = "exchange",
            ["Jmp"] = "flowJump",
            ["Call"] = "flowCall",
            ["Ret"] = "flowStackJump",
            ["Push"] = "Stack.push",
            ["Pop"] = "pop(Stack)",
            ["Nop"] = "cpu.noOperation",
            ["Hlt"] = "cpu.halt",
            ["Cpu"] = "cpu",
            ["Alu"] = "destino.verbo(fuente)",
            [".alu"] = "destino.verbo(fuente)",
        };

        for (var index = 0; index <= 15; index++)
        {
            names[$"Gpr{index}"] = $"gpr{index}";
        }

        for (var index = 8; index <= 15; index++)
        {
            names[$"R{index}"] = $"gpr{index}";
            names[$"R{index}d"] = $"gpr{index}:32";
            names[$"R{index}w"] = $"gpr{index}:16";
            names[$"R{index}b"] = $"gpr{index}:8";
        }

        foreach (var condition in new[]
                 {
                     "Je", "Jz", "Jne", "Jnz", "Jc", "Jb", "Jnc", "Jae", "Js", "Jns",
                     "Jo", "Jno", "Jp", "Jnp", "Jbe", "Ja", "Jl", "Jge", "Jle", "Jg",
                 })
        {
            names[condition] = "flowJump";
        }

        return names;
    }
}


