namespace FluentASM.Core.Semantics;

/// <summary>
/// Entrada del catálogo de puertos hardware: nombre canónico, dirección de E/S
/// y ancho físico en bytes. Los puertos de 1 byte (<c>0x00`–`0xFF</c>) caben en
/// el inmediato <c>imm8</c> de <c>IN</c>/<c>OUT</c>; los de 2 bytes
/// (<c>0x0100`–`0xFFFF</c>) solo se direccionan con <c>DX</c> (<c>gpr2:16</c>).
/// </summary>
/// <param name="Name">Nombre canónico del puerto (sin el prefijo <c>port.</c>).</param>
/// <param name="Address">Dirección de E/S de 16 bits.</param>
/// <param name="WidthBytes">Ancho físico: <c>1</c> (<c>byte:1</c>) o <c>2</c> (<c>byte:2</c>).</param>
/// <param name="Description">Descripción hardware del puerto.</param>
public sealed record PortEntry(string Name, int Address, int WidthBytes, string Description)
{
    /// <summary>Nombre cualificado con el que se escribe en el código (<c>port.com1</c>).</summary>
    public string QualifiedName => "port." + Name;

    /// <summary>Dirección formateada en hexadecimal con al menos 2 dígitos.</summary>
    public string AddressHex => "0x" + Address.ToString("X4");

    /// <summary>Ancho físico formateado como magnitud (<c>byte:1</c> o <c>byte:2</c>).</summary>
    public string WidthDisplay => "byte:" + WidthBytes;

    /// <summary>
    /// Indica si la dirección cabe en el inmediato <c>imm8</c> de <c>IN</c>/<c>OUT</c>
    /// (<c>0x00`–`0xFF</c>) y por tanto admite <c>address</c> directo sin cargar
    /// <c>gpr2</c> previamente.
    /// </summary>
    public bool SupportsDirectAddress => Address is >= 0 and <= 0xFF;
}

/// <summary>
/// Catálogo fijo de puertos hardware con nombre (<c>port.com1</c>, <c>port.pic1</c>, ...).
/// Los puertos no se declaran en <c>.data</c>: forman parte del hardware.
/// </summary>
public static class PortCatalog
{
    private static readonly PortEntry[] Entries =
    [
        // Puertos de 2 bytes (solo DX / gpr2:16).
        new("com1", 0x03F8, 2, "UART serie COM1: dato de transmisor/receptor"),
        new("com2", 0x02F8, 2, "UART serie COM2: dato de transmisor/receptor"),
        // Puertos de 1 byte (inmediato imm8 de IN/OUT).
        new("pic1", 0x0020, 1, "PIC maestro: comando/estado de interrupciones"),
        new("pic1Data", 0x0021, 1, "PIC maestro: dato de interrupciones"),
        new("pitChannel0", 0x0040, 1, "PIT contador 0: dato del temporizador"),
        new("pitCommand", 0x0043, 1, "PIT: comando de modo de contador"),
        new("ps2Data", 0x0060, 1, "Controladora PS/2: dato de teclado"),
        new("ps2Status", 0x0064, 1, "Controladora PS/2: estado/entrada"),
        new("cmosAddr", 0x0070, 1, "CMOS/RTC: índice de registro"),
        new("cmosData", 0x0071, 1, "CMOS/RTC: dato de registro"),
        new("postDebug", 0x0080, 1, "Puerto de depuración POST (código de arranque)"),
        new("pic2", 0x00A0, 1, "PIC esclavo: comando/estado de interrupciones"),
        new("pic2Data", 0x00A1, 1, "PIC esclavo: dato de interrupciones"),
    ];

    /// <summary>Entradas completas del catálogo, en orden de declaración.</summary>
    public static IReadOnlyList<PortEntry> All => Entries;

    /// <summary>Nombres de puerto admitidos en Fase 1.</summary>
    public static string Names => string.Join(", ", Entries.Select(entry => entry.QualifiedName));

    /// <summary>Resuelve el nombre de un puerto a su dirección de E/S de 16 bits.</summary>
    public static bool TryGetAddress(string name, out int address)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach (var entry in Entries)
        {
            if (string.Equals(entry.Name, name, StringComparison.Ordinal))
            {
                address = entry.Address;
                return true;
            }
        }

        address = 0;
        return false;
    }

    /// <summary>Resuelve un puerto completo (dirección, ancho y descripción).</summary>
    public static bool TryGetEntry(string name, out PortEntry entry)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach (var candidate in Entries)
        {
            if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
            {
                entry = candidate;
                return true;
            }
        }

        entry = null!;
        return false;
    }

    /// <summary>Busca el nombre canónico de un puerto a partir de su dirección.</summary>
    public static bool TryGetName(int address, out string name)
    {
        foreach (var entry in Entries)
        {
            if (entry.Address == address)
            {
                name = entry.Name;
                return true;
            }
        }

        name = string.Empty;
        return false;
    }
}