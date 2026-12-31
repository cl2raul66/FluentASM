using CommunityToolkit.Mvvm.ComponentModel;
using FluentASM_IDE.Helpers;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Models;

/// <summary>
/// Categoría dinámica del overlay. Sus categorías proceden de los metadatos
/// del LSP; la IDE no mantiene catálogos del lenguaje.
/// </summary>
public partial class CompletionCategory : ObservableObject
{
    private static readonly SolidColorBrush ActiveBackground = ThemeResources.Brush("AccentFillBrush");
    private static readonly SolidColorBrush InactiveBackground = ThemeResources.Brush("TransparentBrush");
    private static readonly SolidColorBrush ActiveForeground = ThemeResources.Brush("OnAccentBrush");
    private static readonly SolidColorBrush InactiveForeground = ThemeResources.Brush("MutedBrush");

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
    public SolidColorBrush IconBrush { get; set; } = ThemeResources.Brush("PrimaryBrush");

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
        string resource = category switch
        {
            "Verbos" => "CategoryVerbBrush",
            "Registros" or "Registros / unidades" => "CategoryRegisterBrush",
            "Banderas" => "CategoryFlagBrush",
            "Puertos" => "CategoryPortBrush",
            "Diagnósticos" => "CategoryDiagnosticBrush",
            "Flujo" => "CategoryFlowBrush",
            "Magnitudes" => "CategoryMagnitudeBrush",
            "Contexto" => "CategoryContextBrush",
            "Directivas" => "CategoryDirectiveBrush",
            "Legacy (prohibido)" => "CategoryLegacyBrush",
            _ => "CategoryVerbBrush",
        };

        return ThemeResources.Brush(resource);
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
