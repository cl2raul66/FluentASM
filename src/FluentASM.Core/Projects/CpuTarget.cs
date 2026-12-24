namespace FluentASM.Core.Projects;

/// <summary>
/// Características de la ISA x64 que el target declara soportar. El lenguaje se
/// gatea contra este descriptor: un verbo que exija una característica ausente se
/// rechaza en compilación (<c>FASM4027</c>) sin que el compilador la emule.
/// </summary>
[Flags]
public enum CpuFeature
{
    /// <summary>Sin extensiones: x86-64 base.</summary>
    None = 0,

    /// <summary>Bit Manipulation Instruction Set 1 (<c>BZHI</c>, <c>PDEP</c>, <c>POPCNT</c>…).</summary>
    Bmi1 = 1 << 0,

    /// <summary>Bit Manipulation Instruction Set 2 (<c>SHRX</c>, <c>BEXTR</c>, <c>RORX</c>…).</summary>
    Bmi2 = 1 << 1,

    /// <summary>Advanced Vector Extensions 2.</summary>
    Avx2 = 1 << 2,
}

/// <summary>
/// Descriptor de CPU de un proyecto FluentASM: el nivel de características de la
/// ISA que el compilador asume al validar y emitir (<c>.fproj</c>, claves
/// <c>cpu</c> y <c>features</c>).
/// </summary>
/// <remarks>
/// La autoridad es la especificación de la arquitectura, no el emulador: QEMU se
/// lanza con <c>-cpu max</c> para aproximar la ISA, pero el gateo de compilación
/// manda este descriptor. El preset por defecto es <see cref="Baseline"/> (x86-64
/// base, sin BMI2) para que un <c>.fproj</c> que no declare <c>cpu</c> no emita
/// instrucciones que el hardware mínimo no garantice.
/// </remarks>
public sealed record CpuTarget
{
    private CpuTarget(string name, CpuFeature features)
    {
        Name = name;
        Features = features;
    }

    /// <summary>Nombre del preset declarado (<c>baseline</c>, <c>haswell</c>, <c>max</c> o <c>explicito</c>).</summary>
    public string Name { get; }

    /// <summary>Conjunto de características de ISA declaradas.</summary>
    public CpuFeature Features { get; }

    /// <summary>x86-64 base sin extensiones; preset por defecto cuando el <c>.fproj</c> no declara <c>cpu</c>.</summary>
    public static CpuTarget Baseline { get; } = new("baseline", CpuFeature.None);

    /// <summary>Preset Intel Haswell: BMI1, BMI2 y AVX2.</summary>
    public static CpuTarget Haswell { get; } =
        new("haswell", CpuFeature.Bmi1 | CpuFeature.Bmi2 | CpuFeature.Avx2);

    /// <summary>
    /// Todas las características conocidas; equivale a lanzar QEMU con
    /// <c>-cpu max</c> y se usa en el arnés de samples.
    /// </summary>
    public static CpuTarget Max { get; } =
        new("max", CpuFeature.Bmi1 | CpuFeature.Bmi2 | CpuFeature.Avx2);

    /// <summary>Indica si el target declara una característica.</summary>
    public bool Has(CpuFeature feature) => (Features & feature) == feature && feature != CpuFeature.None;

    /// <summary>Indica si el target declara BMI2 (requisito de <c>bitExtract</c>).</summary>
    public bool HasBmi2 => Has(CpuFeature.Bmi2);

    /// <summary>Lista de presets admitidos, para mensajes de diagnóstico.</summary>
    public const string SupportedPresets = "baseline, haswell, max";

    /// <summary>Lista de características admitidas en <c>features</c>, para mensajes de diagnóstico.</summary>
    public const string SupportedFeatures = "bmi1, bmi2, avx2";

    /// <summary>Interpreta el valor de la clave <c>cpu</c> de un <c>.fproj</c>.</summary>
    public static bool TryParsePreset(string? value, out CpuTarget target)
    {
        switch (value)
        {
            case "baseline":
                target = Baseline;
                return true;

            case "haswell":
                target = Haswell;
                return true;

            case "max":
                target = Max;
                return true;

            default:
                target = Baseline;
                return false;
        }
    }

    /// <summary>Interpreta una característica de la lista <c>features</c>.</summary>
    public static bool TryParseFeature(string? value, out CpuFeature feature)
    {
        switch (value)
        {
            case "bmi1":
                feature = CpuFeature.Bmi1;
                return true;

            case "bmi2":
                feature = CpuFeature.Bmi2;
                return true;

            case "avx2":
                feature = CpuFeature.Avx2;
                return true;

            default:
                feature = CpuFeature.None;
                return false;
        }
    }

    /// <summary>Combina un preset con características explícitas de <c>features</c>.</summary>
    public static CpuTarget Combine(CpuTarget preset, CpuFeature features) =>
        preset.Features == features
            ? preset
            : new CpuTarget("explicito", preset.Features | features);
}