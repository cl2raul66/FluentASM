using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FluentASM_IDE.Models;

/// <summary>
/// Fila de la paleta de comandos y ayuda. Puede representar un comando, una
/// entrada de referencia de sintaxis o un encabezado de sección.
/// </summary>
public partial class CommandPaletteItem : ObservableObject, ICommandPaletteItem
{
    /// <summary>Texto visible del comando o del encabezado.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>
    /// Contexto mínimo que necesita el comando para poder ejecutarse.
    /// </summary>
    public CommandContext Context { get; set; } = CommandContext.Always;

    /// <summary>
    /// Indica si la visibilidad depende además de un contexto LSP por posición
    /// (por ejemplo, una referencia de rutina bajo el caret).
    /// </summary>
    public bool RequiresCaretContext { get; set; }

    /// <summary>
    /// Indica si el comando puede ejecutarse con el contexto actual.
    /// </summary>
    public bool IsApplicable(bool hasProject, bool hasDocument) => Context switch
    {
        CommandContext.Always => true,
        CommandContext.Document => hasDocument,
        CommandContext.Project => hasProject,
        _ => false
    };

    /// <summary>
    /// Descripción del comando. Es observable para que los elementos con
    /// estado reflejen el cambio sin reabrir la paleta.
    /// </summary>
    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    /// <summary>Atajo de teclado visible, escrito para teclado inglés.</summary>
    public string Shortcut { get; set; } = string.Empty;

    /// <summary>Categoría visible del elemento.</summary>
    public string Category { get; set; } = "Comandos (/)";

    /// <summary>Icono vectorial del elemento.</summary>
    public FluentIconKind Icon { get; set; } = FluentIconKind.Code;

    /// <summary>Color hexadecimal del icono.</summary>
    public string IconColorKey { get; set; } = "CategoryVerbBrush";

    /// <summary>Indica si el elemento es un comando ejecutable.</summary>
    public bool IsCommand { get; set; } = true;

    /// <summary>
    /// Indica si la fila es una referencia estática de ayuda y no una acción.
    /// Las referencias solo se muestran al filtrar, fuera de la vista inicial.
    /// </summary>
    public bool IsReference { get; set; }

    /// <summary>
    /// Marca una fila que solo es un encabezado de sección («Más usados»,
    /// «Todos»). No se puede seleccionar ni ejecutar.
    /// </summary>
    public bool IsSectionHeader { get; set; }

    /// <summary>
    /// Indica si la fila participa en la navegación con teclado.
    /// </summary>
    public bool IsSelectable { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemBackground))]
    [NotifyPropertyChangedFor(nameof(ActiveIndicatorVisibility))]
    public partial bool IsActive { get; set; }

    public SolidColorBrush ItemBackground => PaletteItemTheme.ItemBackground(IsActive);

    public Visibility ActiveIndicatorVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;

    public Visibility HeaderVisibility => IsSectionHeader ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Visibilidad del badge de atajo. Un elemento sin atajo no dibuja el
    /// contenedor vacío: si no hay dato, no hay badge.
    /// </summary>
    public Visibility ShortcutVisibility => string.IsNullOrWhiteSpace(Shortcut) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility RowVisibility => IsSectionHeader ? Visibility.Collapsed : Visibility.Visible;

    public SolidColorBrush IconBrush => PaletteItemTheme.IconBrush(IconColorKey);

    public void RefreshTheme() => OnPropertyChanged(nameof(ItemBackground));
}
