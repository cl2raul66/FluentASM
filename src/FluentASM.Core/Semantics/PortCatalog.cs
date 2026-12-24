namespace FluentASM.Core.Semantics;

/// <summary>
/// Catálogo fijo de puertos hardware con nombre (<c>port.com1</c>, ...).
/// Los puertos no se declaran en <c>.data</c>: forman parte del hardware.
/// </summary>
public static class PortCatalog
{
    private static readonly (string Name, int Address)[] Entries =
    [
        ("com1", 0x03F8),
        ("com2", 0x02F8),
    ];

    /// <summary>Nombres de puerto admitidos en Fase 1.</summary>
    public static string Names => string.Join(", ", Entries.Select(entry => $"port.{entry.Name}"));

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
