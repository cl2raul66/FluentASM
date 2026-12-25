using System;
using System.Collections.Immutable;
using CoreDiagnostics = FluentASM.Core.Diagnostics;
using CoreSemantics = FluentASM.Core.Semantics;
using CoreSyntax = FluentASM.Core.Syntax;

namespace FluentASM.Core.Catalog;

/// <summary>Porción aplicada sobre un registro.</summary>
public sealed record RegisterViewDescriptor(
    string Suffix,
    string Name,
    int Bits,
    string Effect)
{
    public static readonly RegisterViewDescriptor Full = new("", "Completo (64 bits)", 64, "Reemplaza los 64 bits");
    public static readonly RegisterViewDescriptor Low32 = new(":32", "32 bits bajos", 32, "Zero-extend: pone a cero bits 32-63");
    public static readonly RegisterViewDescriptor Low16 = new(":16", "16 bits bajos", 16, "Merge: conserva bits 16-63");
    public static readonly RegisterViewDescriptor Low8 = new(":8", "8 bits bajos", 8, "Merge: conserva bits 8-63");
    public static readonly RegisterViewDescriptor High8 = new(":8..15", "Bits 8..15", 8, "Merge: solo existe en gpr0-gpr3");
    public static readonly RegisterViewDescriptor Member = new(".member", "Miembro semantico", 1, "Miembro de frf/ipr");
}

/// <summary>Descriptor de un registro de proposito general <c>gprN</c>.</summary>
public sealed record GprDescriptor(
    string Name,
    int Index,
    ImmutableArray<RegisterViewDescriptor> ValidViews,
    bool IsVolatile,
    string Role,
    string HardwareRef)
{
    public string CanonicalName => Name;
    public ImmutableArray<string> ViewNames => ValidViews.Select(v => v.Suffix).ToImmutableArray();
}

/// <summary>Descriptor de una unidad fisica no-GPR (frf, ipr, Stack, Cpu, Port).</summary>
public sealed record UnitDescriptor(
    string Name,
    string Description,
    CoreSemantics.RegisterUnit Unit,
    ImmutableArray<RegisterViewDescriptor> ValidViews,
    ImmutableArray<string> Members)
{
    public bool IsGpr => Unit == CoreSemantics.RegisterUnit.Gpr;
}

/// <summary>
/// Descriptor de un puerto del catálogo de E/S (<c>port.com1</c>, <c>port.pic1</c>…).
/// Proyecta <see cref="CoreSemantics.PortEntry"/> con sus datos de presentación.
/// </summary>
public sealed record PortDescriptor(
    string Name,
    int Address,
    int WidthBytes,
    string Description)
{
    /// <summary>Nombre cualificado (<c>port.com1</c>).</summary>
    public string CanonicalName => "port." + Name;

    /// <summary>Dirección hexadecimal con 4 dígitos (<c>0x03F8</c>).</summary>
    public string AddressHex => "0x" + Address.ToString("X4");

    /// <summary>Ancho físico como magnitud (<c>byte:1</c> o <c>byte:2</c>).</summary>
    public string WidthDisplay => "byte:" + WidthBytes;

    /// <summary>
    /// Indica si la dirección cabe en el inmediato <c>imm8</c> (<c>0x00`–`0xFF</c>)
    /// y admite <c>address</c> directo en <c>port.outputIO</c>/<c>port.inputIO</c>.
    /// </summary>
    public bool SupportsDirectAddress => Address is >= 0 and <= 0xFF;
}

/// <summary>Descriptor de una bandera fisica de <c>frf</c>.</summary>
public sealed record FlagDescriptor(
    string Name,
    CoreSemantics.FlagSet Flag,
    int Bit,
    string PhysicalMeaning,
    string WhoUpdates)
{
    public string CanonicalName => $"frf.{Name}";
}

/// <summary>Alias legible para una condicion de salto.</summary>
public sealed record FlagAliasDescriptor(
    string Alias,
    string CanonicalForm,
    string BitsEvaluated)
{
    public string DisplayName => $"{Alias} ({CanonicalForm})";
}

/// <summary>Descriptor de un verbo canonico.</summary>
public sealed record VerbDescriptor(
    string Name,
    string Description,
    ImmutableArray<string> Receivers,
    int MinArguments,
    int MaxArguments,
    string SemanticDescription,
    ImmutableArray<string> Inputs,
    ImmutableArray<string> Modifies,
    string Returns,
    string FlagsAffected,
    string? SignatureOverride = null)
{
    public string CanonicalName => Name;

    /// <summary>Firma legible del verbo; los verbos con forma propia la sustituyen.</summary>
    public string Signature => SignatureOverride
        ?? $"{Name}({string.Join(", ", Receivers)}) args:{MinArguments}..{MaxArguments}";
}

/// <summary>Descriptor de una magnitud fisica <c>Bit:N</c> o <c>Byte:N</c>.</summary>
public sealed record MagnitudeDescriptor(
    string Name,
    string Description,
    string Syntax,
    string UsageContext)
{
    public string CanonicalName => Name;
}

/// <summary>Constructor fluido de nivel superior (<c>.data</c>, <c>.execute</c>, <c>.initialize</c>).</summary>
/// <remarks>
/// La aridad permite que la IDE y el LSP distingan una llamada sin argumentos
/// (<c>.initialize()</c>) de una llamada con lambda (<c>.data(dt -> { ... })</c>).
/// </remarks>
public sealed record FlowConstructorDescriptor(
    string Name,
    string Description,
    string Syntax,
    string SemanticDescription,
    int MinArguments,
    int MaxArguments)
{
    public string CanonicalName => Name;

    /// <summary>Indica si el constructor espera una lambda como argumento.</summary>
    public bool RequiresLambda => MaxArguments > 0;
}

/// <summary>Directiva dentro de <c>.data</c> o <c>.execute</c>.</summary>
/// <remarks>
/// No expone aridad: todas las directivas invocables (<c>define</c>, <c>routines</c>,
/// <c>id</c>, <c>returns</c>, <c>run</c>, <c>value</c>, <c>target</c>, <c>inputs</c>,
/// <c>output</c>) exigen al menos un argumento y el resto de entradas
/// (<c>if</c>, <c>not</c>, <c>and</c>, <c>or</c>, <c>equal</c>, <c>unequal</c>)
/// no son formas de llamada. Si en el futuro se añade una directiva de cero
/// argumentos, este descriptor deberá exponer <c>MinArguments</c>/<c>MaxArguments</c>.
/// </remarks>
public sealed class DirectiveDescriptor
{
    public string Name { get; init; }
    public string CanonicalName { get; init; }
    public string Context { get; init; }
    public string Syntax { get; init; }
    public string Description { get; init; }
    public string FullSyntax => $"{Context} -> {CanonicalName}";

    public DirectiveDescriptor(string name, string canonicalName, string context, string syntax, string description)
    {
        Name = name;
        CanonicalName = canonicalName;
        Context = context;
        Syntax = syntax;
        Description = description;
    }
}

/// <summary>Plantilla canónica de snippet para una instrucción compleja.</summary>
/// <param name="Key">Identificador estable de la plantilla.</param>
/// <param name="Title">Título visible del snippet.</param>
/// <param name="Template">Texto con marcadores <c>$0</c> y <c>${n:predeterminado}</c>.</param>
/// <param name="Description">Explicación de la forma canónica.</param>
public sealed record SnippetDescriptor(
    string Key,
    string Title,
    string Template,
    string Description)
{
    public string CanonicalName => Key;
}

/// <summary>Palabra contextual (<c>defaultValue</c>, <c>if</c>, <c>not</c>, etc.).</summary>
public sealed record ContextualKeywordDescriptor(
    string Name,
    string Description,
    string Syntax,
    string Usage)
{
    public string CanonicalName => Name;
}

/// <summary>Descriptor de un codigo de diagnostico <c>FASMxxxx</c>.</summary>
public sealed record DiagnosticDescriptor(
    string Code,
    string Id,
    string Message,
    CoreDiagnostics.DiagnosticSeverity Severity,
    string Category)
{
    public string FullCode => Code;
}