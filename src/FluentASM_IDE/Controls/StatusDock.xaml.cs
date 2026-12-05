using FluentASM_IDE.Models;
using FluentASM_IDE.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentASM_IDE.Controls;

/// <summary>
/// Dock de estado inferior. Recibe su estado de <see cref="StatusDockViewModel"/>
/// y delega en el host la acción de formatear, que necesita acceso al editor.
/// </summary>
public sealed partial class StatusDock : UserControl
{
    public static readonly DependencyProperty ViewModelProperty =
        DependencyProperty.Register(nameof(ViewModel), typeof(StatusDockViewModel), typeof(StatusDock),
            new PropertyMetadata(null));

    /// <summary>ViewModel que alimenta la telemetría del dock.</summary>
    public StatusDockViewModel? ViewModel
    {
        get => (StatusDockViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Se produce al pulsar «Formatear».</summary>
    public event EventHandler? FormatRequested;

    /// <summary>Se produce al pulsar «Abrir proyecto…» en el estado vacío.</summary>
    public event EventHandler? OpenProjectRequested;

    /// <summary>Se produce al pulsar la parte principal del selector.</summary>
    public event EventHandler? NextProjectRequested;

    /// <summary>Indica si el menú del selector está abierto.</summary>
    public bool IsProjectMenuOpen { get; private set; }

    public StatusDock()
    {
        InitializeComponent();
    }

    private void OnFormatButtonClick(object sender, RoutedEventArgs e)
    {
        FormatRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpenProjectClick(object sender, RoutedEventArgs e)
    {
        OpenProjectRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnProjectSelectorClick(object sender, SplitButtonClickEventArgs e)
    {
        NextProjectRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnProjectMenuOpened(object sender, object e) => IsProjectMenuOpen = true;

    private void OnProjectMenuClosed(object sender, object e) => IsProjectMenuOpen = false;

    /// <summary>
    /// Rellena el menú con los proyectos del workspace y las fuentes del
    /// proyecto activo, conservando el estado de selección y de cambios.
    /// </summary>
    private void OnProjectMenuOpening(object sender, object e)
    {
        if (sender is not MenuFlyout menu)
        {
            return;
        }

        menu.Items.Clear();
        StatusDockViewModel? viewModel = ViewModel;
        if (viewModel is null)
        {
            return;
        }

        if (!viewModel.IsWorkspace)
        {
            menu.Items.Add(new MenuFlyoutItem
            {
                Text = string.IsNullOrEmpty(viewModel.ProjectDisplayTitle)
                    ? "Proyecto simple"
                    : viewModel.ProjectDisplayTitle,
                IsEnabled = false
            });
            return;
        }

        foreach (WorkspaceProjectItem project in viewModel.WorkspaceProjects)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = project.IsDirty
                    ? $"{project.Name} ({project.Role}) · modificado"
                    : $"{project.Name} ({project.Role})",
                IsChecked = project.IsActive
            };
            string projectName = project.Name;
            item.Click += (_, _) => viewModel.RequestProjectActivation(projectName);
            menu.Items.Add(item);
        }

        if (viewModel.WorkspaceSources.Count == 0)
        {
            return;
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (WorkspaceSourceItem source in viewModel.WorkspaceSources)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = source.IsDirty
                    ? $"{source.Name} · modificado"
                    : source.Name,
                IsChecked = source.IsActive
            };
            string fullPath = source.FullPath;
            item.Click += (_, _) => viewModel.RequestDocumentActivation(fullPath);
            menu.Items.Add(item);
        }
    }
}
