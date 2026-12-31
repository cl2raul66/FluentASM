using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentASM_IDE.Models;

/// <summary>
/// Categoría dinámica del overlay. Sus categorías proceden de los metadatos
/// del LSP; la IDE no mantiene catálogos del lenguaje.
/// </summary>
public partial class CompletionCategory : ObservableObject
{
    private static readonly SolidColorBrush ActiveBackground = new(Color.FromArgb(255, 0, 103, 192));
    private static readonly SolidColorBrush InactiveBackground = new(Color.FromArgb(0, 0, 0, 0));
    private static readonly SolidColorBrush ActiveForeground = new(Color.FromArgb(255, 255, 255, 255));
    private static readonly SolidColorBrush InactiveForeground = new(Color.FromArgb(255, 74, 79, 87));
    private static readonly Dictionary<string, SolidColorBrush> IconBrushCache = new(StringComparer.Ordinal);

    private bool _isActive;

    public CompletionCategory(string key, string displayName)
    {
        Key = key;
        DisplayName = displayName;
        Icon = IconFor(key);
        //IconBrush = BrushForCategory(key);
    }

    public string Key { get; }
    public string DisplayName { get; }
    public FluentIconKind Icon { get; }
    public SolidColorBrush IconBrush { get; set; } = (SolidColorBrush)Microsoft.UI.Xaml.Application.Current.Resources["PrimaryBrush"];

    /// <summary>
    /// Icono oficial de Fluent UI System Icons por categoría canónica del LSP.
    /// La IDE no define catálogos del lenguaje: solo asocia cada categoría a un glifo.
    /// </summary>
    public static FluentIconKind IconFor(string category) => category switch
    {
        "Todos" => FluentIconKind.Outline,
        "Verbos" => FluentIconKind.Code,
        "Registros" or "Registros / unidades" => FluentIconKind.Variable,
        "Banderas" => FluentIconKind.Flag,
        "Puertos" => FluentIconKind.Plug,
        "Diagnósticos" => FluentIconKind.Error,
        "Flujo" => FluentIconKind.Flow,
        "Magnitudes" => FluentIconKind.NumberSymbol,
        "Contexto" => FluentIconKind.Field,
        "Directivas" => FluentIconKind.Settings,
        "Legacy (prohibido)" => FluentIconKind.Blocked,
        _ => FluentIconKind.Code,
    };

    private static SolidColorBrush BrushForCategory(string category)
    {
        string hex = category switch
        {
            "Verbos" => "#60CDFF",
            "Registros" or "Registros / unidades" => "#81CFFF",
            "Banderas" => "#FF9E9E",
            "Puertos" => "#9EE8C8",
            "Diagnósticos" => "#FFB454",
            "Flujo" => "#C4A8FF",
            "Magnitudes" => "#A4C9DE",
            "Contexto" => "#BDC8CF",
            "Directivas" => "#FFD4BE",
            "Legacy (prohibido)" => "#FF8080",
            _ => "#60CDFF",
        };

        if (IconBrushCache.TryGetValue(hex, out var cached))
        {
            return cached;
        }

        string digits = hex.TrimStart('#');
        byte r = Convert.ToByte(digits[..2], 16);
        byte g = Convert.ToByte(digits.Substring(2, 2), 16);
        byte b = Convert.ToByte(digits.Substring(4, 2), 16);
        var brush = new SolidColorBrush(Color.FromArgb(255, r, g, b));
        IconBrushCache[hex] = brush;
        return brush;
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
            {
                return;
            }

            _isActive = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Background));
            OnPropertyChanged(nameof(ForegroundBrush));
            OnPropertyChanged(nameof(DisplayIconBrush));
        }
    }

    public SolidColorBrush Background => IsActive ? ActiveBackground : InactiveBackground;

    public SolidColorBrush ForegroundBrush => IsActive ? ActiveForeground : InactiveForeground;

    /// <summary>Icono blanco en el chip activo; color de categoría en los inactivos.</summary>
    public SolidColorBrush DisplayIconBrush => IsActive ? ActiveForeground : IconBrush;

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(Background));
    }
}
