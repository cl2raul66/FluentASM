using CommunityToolkit.Mvvm.ComponentModel;
using FluentASM_IDE.Helpers;
using FluentASM.Lsp.Protocol;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Models;

/// <summary>
/// Categoría dinámica del overlay. Sus categorías proceden de los metadatos
/// del LSP; la IDE no mantiene catálogos del lenguaje. El ícono, el color y
/// el tamaño se resuelven a través de <see cref="IntelliSenseVisualPolicy"/>
/// a partir del <c>Visual</c> declarado en <c>fdoc.json</c> (Decisión 0049).
/// </summary>
public partial class CompletionCategory : ObservableObject
{
    private static readonly SolidColorBrush ActiveBackground = ThemeResources.Brush("AccentFillBrush");
    private static readonly SolidColorBrush InactiveBackground = ThemeResources.Brush("TransparentBrush");
    private static readonly SolidColorBrush ActiveForeground = ThemeResources.Brush("OnAccentBrush");
    private static readonly SolidColorBrush InactiveForeground = ThemeResources.Brush("MutedBrush");

    private bool _isActive;

    public CompletionCategory(string key, string displayName, LspIconVisual? visual = null)
    {
        Key = key;
        DisplayName = displayName;
        ResolvedVisual resolved = IntelliSenseVisualPolicy.Instance.Resolve(
            visual, key, VisualSlot.CategoryChip);
        Icon = resolved.Icon;
        IconColorKey = resolved.ColorKey;
        IconSize = resolved.SizeDip;
    }

    public string Key { get; }
    public string DisplayName { get; }
    public FluentIconKind Icon { get; }
    /// <summary>Clave del recurso de tema de <c>App.xaml</c> para el color del ícono.</summary>
    public string IconColorKey { get; }
    /// <summary>Tamaño en DIP resuelto para el chip de esta categoría.</summary>
    public double IconSize { get; }
    public SolidColorBrush IconBrush => ThemeResources.Brush(IconColorKey);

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
