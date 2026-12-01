using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FluentASM_IDE.Models;
using FluentASM_IDE.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace FluentASM_IDE.Controls;

/// <summary>
/// Superficie modal de la paleta de incidencias (errores y advertencias).
/// <para>
/// No comparte diseño ni comportamiento con la paleta de comandos: aquí no
/// hay filtro de texto, las dos listas (errores y advertencias) se alternan con
/// <c>Ctrl+Tab</c> y la navegación se limita a las incidencias del documento
/// activo.
/// </para>
/// </summary>
public sealed partial class IncidentsPaletteOverlay : UserControl
{
    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(IncidentsPaletteOverlay),
            new PropertyMetadata(false, OnIsOpenChangedStatic));

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(ObservableCollection<IncidentsPaletteItem>), typeof(IncidentsPaletteOverlay),
            new PropertyMetadata(null, OnItemsSourceChangedStatic));

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(IncidentsPaletteItem), typeof(IncidentsPaletteOverlay),
            new PropertyMetadata(null, OnSelectedItemChangedStatic));

    public static readonly DependencyProperty ViewModelProperty =
        DependencyProperty.Register(nameof(ViewModel), typeof(IncidentsPaletteViewModel), typeof(IncidentsPaletteOverlay),
            new PropertyMetadata(null));

    /// <summary>Abre o cierra la paleta. Enlazable en modo TwoWay.</summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    /// <summary>Incidencias visibles de la sección activa.</summary>
    public ObservableCollection<IncidentsPaletteItem>? ItemsSource
    {
        get => (ObservableCollection<IncidentsPaletteItem>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>Incidencia activa (resaltada) dentro de la lista.</summary>
    public IncidentsPaletteItem? SelectedItem
    {
        get => (IncidentsPaletteItem?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>ViewModel que resuelve la incidencia elegida.</summary>
    public IncidentsPaletteViewModel? ViewModel
    {
        get => (IncidentsPaletteViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>Se produce cuando la paleta se cierra.</summary>
    public event EventHandler? Closed;

    private bool _focusPending;
    private int _focusAttempts;

    private const int MaxDeferredFocusAttempts = 2;

    public IncidentsPaletteOverlay()
    {
        InitializeComponent();
        UpdateVisibility();
    }

    /// <summary>
    /// Lleva el foco al receptor de teclado de la paleta. No hay caja de
    /// filtrado, así que el foco vive en un control invisible que solo
    /// reenvía las teclas de navegación.
    /// </summary>
    public void FocusInput()
    {
        UpdateVisibility();
        PaletteRoot.UpdateLayout();

        IncidentsFocusBox.Focus(FocusState.Programmatic);
        ScheduleDeferredFocus(DispatcherQueuePriority.Normal);
    }

    private void ScheduleDeferredFocus(DispatcherQueuePriority priority)
    {
        if (_focusPending || _focusAttempts >= MaxDeferredFocusAttempts)
        {
            return;
        }

        DispatcherQueue? queue = DispatcherQueue;
        if (queue is null)
        {
            return;
        }

        _focusPending = true;
        queue.TryEnqueue(priority, () =>
        {
            _focusPending = false;

            if (!IsOpen)
            {
                return;
            }

            if (!IncidentsFocusBox.Focus(FocusState.Programmatic))
            {
                PaletteRoot.UpdateLayout();
                IncidentsFocusBox.Focus(FocusState.Programmatic);
            }

            _focusAttempts++;

            if (!HasInputFocus())
            {
                ScheduleDeferredFocus(DispatcherQueuePriority.Low);
            }
        });
    }

    private bool HasInputFocus()
    {
        XamlRoot? root = IncidentsFocusBox.XamlRoot;
        if (root is null)
        {
            return false;
        }

        return ReferenceEquals(FocusManager.GetFocusedElement(root), IncidentsFocusBox);
    }

    private static void OnIsOpenChangedStatic(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not IncidentsPaletteOverlay control)
        {
            return;
        }

        control.UpdateVisibility();

        if (control.IsOpen)
        {
            control._focusAttempts = 0;
            control.FocusInput();
        }
        else
        {
            control.Closed?.Invoke(control, EventArgs.Empty);
        }
    }

    private static void OnItemsSourceChangedStatic(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not IncidentsPaletteOverlay control)
        {
            return;
        }

        if (e.OldValue is ObservableCollection<IncidentsPaletteItem> oldCollection)
        {
            oldCollection.CollectionChanged -= control.OnItemsCollectionChanged;
        }

        if (e.NewValue is ObservableCollection<IncidentsPaletteItem> newCollection)
        {
            newCollection.CollectionChanged += control.OnItemsCollectionChanged;
        }

        control.SyncSelection();
    }

    private static void OnSelectedItemChangedStatic(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is IncidentsPaletteOverlay control)
        {
            control.ApplyActiveState(e.NewValue as IncidentsPaletteItem);
        }
    }

    private void UpdateVisibility()
    {
        PaletteRoot.Visibility = IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        SyncSelection();
    }

    private void SyncSelection()
    {
        if (ItemsSource is null)
        {
            return;
        }

        if (SelectedItem is not null && IndexOf(SelectedItem) >= 0)
        {
            return;
        }

        SelectedItem = ItemsSource.Count > 0 ? ItemsSource[0] : null;
    }

    private void ApplyActiveState(IncidentsPaletteItem? selected)
    {
        if (ItemsSource is null)
        {
            return;
        }

        foreach (IncidentsPaletteItem item in ItemsSource)
        {
            item.IsActive = ReferenceEquals(item, selected);
        }

        if (selected is not null)
        {
            BringSelectedIntoView(selected);
        }
    }

    private void BringSelectedIntoView(IncidentsPaletteItem selected)
    {
        DispatcherQueue? queue = DispatcherQueue;
        if (queue is null)
        {
            return;
        }

        queue.TryEnqueue(() =>
        {
            if (IncidentsItemsControl.ContainerFromItem(selected) is FrameworkElement element)
            {
                element.StartBringIntoView(new BringIntoViewOptions
                {
                    AnimationDesired = false
                });
            }
        });
    }

    private int IndexOf(IncidentsPaletteItem item)
    {
        if (ItemsSource is null)
        {
            return -1;
        }

        for (int index = 0; index < ItemsSource.Count; index++)
        {
            if (ReferenceEquals(ItemsSource[index], item))
            {
                return index;
            }
        }

        return -1;
    }

    private void SelectNext()
    {
        if (ItemsSource is null || ItemsSource.Count == 0)
        {
            return;
        }

        int count = ItemsSource.Count;
        int index = SelectedItem is null ? -1 : IndexOf(SelectedItem);
        SelectedItem = ItemsSource[(index + 1) % count];
    }

    private void SelectPrevious()
    {
        if (ItemsSource is null || ItemsSource.Count == 0)
        {
            return;
        }

        int count = ItemsSource.Count;
        int index = SelectedItem is null ? 0 : IndexOf(SelectedItem);
        if (index < 0)
        {
            index = 0;
        }

        SelectedItem = ItemsSource[((index - 1) % count + count) % count];
    }

    private void CommitSelected()
    {
        IncidentsPaletteItem? item = SelectedItem ?? ItemsSource?.FirstOrDefault();
        if (item is not null)
        {
            ViewModel?.Execute(item);
        }
    }

    private void Close()
    {
        if (IsOpen)
        {
            IsOpen = false;
        }
    }

    private void OnBackdropPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        Close();
    }

    private void OnPaletteContainerClicked(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
    }

    private void OnEscBadgeClicked(object sender, PointerRoutedEventArgs e)
    {
        Close();
        e.Handled = true;
    }

    private void OnIncidentHover(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element &&
            element.DataContext is IncidentsPaletteItem item)
        {
            SelectedItem = item;
        }
    }

    private void OnIncidentClicked(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element &&
            element.DataContext is IncidentsPaletteItem item)
        {
            ViewModel?.Execute(item);
        }
    }

    private void OnQuickFixClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: IncidentsPaletteItem item })
        {
            ViewModel?.ApplyQuickFix(item);
        }
    }

    private void OnQuickFixPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // Evita que el clic del botón se interprete como selección o
        // ejecución de la fila de incidencia.
        e.Handled = true;
    }

    private void OnErrorsTabClick(object sender, RoutedEventArgs e)
    {
        ViewModel?.SetSection(IncidentSection.Errors);
        RestoreListFocus();
    }

    private void OnWarningsTabClick(object sender, RoutedEventArgs e)
    {
        ViewModel?.SetSection(IncidentSection.Warnings);
        RestoreListFocus();
    }

    /// <summary>
    /// Devuelve el foco a la lista tras pulsar una pestaña.
    /// <para>
    /// El clic deja el foco en el botón y, si se conserva, Intro volvería a
    /// activar esa pestaña en lugar de abrir la incidencia seleccionada. Al
    /// devolver el foco al receptor de teclado de la lista, las flechas y
    /// Intro vuelven a operar sobre los elementos.
    /// </para>
    /// </summary>
    private void RestoreListFocus()
    {
        if (!IsOpen)
        {
            return;
        }

        IncidentsFocusBox.Focus(FocusState.Programmatic);
    }

    private void OnPaletteKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                       CoreVirtualKeyStates.Down) != 0;

        if (isCtrl && e.Key == VirtualKey.Tab)
        {
            ViewModel.ToggleSection();
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case VirtualKey.Escape:
                Close();
                e.Handled = true;
                break;

            case VirtualKey.Down:
                SelectNext();
                e.Handled = true;
                break;

            case VirtualKey.Up:
                SelectPrevious();
                e.Handled = true;
                break;

            case VirtualKey.Enter:
                CommitSelected();
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// Ctrl+Tab alterna errores y advertencias. Se atiende en la fase de
    /// preview para que la navegación de foco no lo consuma antes.
    /// </summary>
    private void OnPalettePreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ViewModel is null)
        {
            return;
        }

        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                       CoreVirtualKeyStates.Down) != 0;

        if (isCtrl && e.Key == VirtualKey.Tab)
        {
            ViewModel.ToggleSection();
            e.Handled = true;
        }
    }
}
