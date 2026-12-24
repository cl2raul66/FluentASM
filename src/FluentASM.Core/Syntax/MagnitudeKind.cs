namespace FluentASM.Core.Syntax;

/// <summary>
/// Magnitudes físicas admitidas por el modelo ATM (ver <c>FLUENT_SYNTAX.md</c> §4).
/// </summary>
public enum MagnitudeKind
{
    /// <summary>El token no es una magnitud.</summary>
    None,

    /// <summary><c>bit</c></summary>
    Bit,

    /// <summary><c>byte</c></summary>
    Byte,

    /// <summary><c>kiloBit</c></summary>
    KiloBit,

    /// <summary><c>megaBit</c></summary>
    MegaBit,

    /// <summary><c>gigaBit</c></summary>
    GigaBit,

    /// <summary><c>teraBit</c></summary>
    TeraBit,

    /// <summary><c>kiloByte</c></summary>
    KiloByte,

    /// <summary><c>megaByte</c></summary>
    MegaByte,

    /// <summary><c>gigaByte</c></summary>
    GigaByte,

    /// <summary><c>teraByte</c></summary>
    TeraByte,
}


