using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using FluentASM_IDE.Models;
using FluentASM_IDE.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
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
/// <para>
/// La lista se ordena de causa raíz a afectados y, al recorrerla, el editor
/// desplaza el documento para que la línea inspeccionada quede en la zona
/// segura: la parte del viewport que la paleta no cubre.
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

    /// <summary>
    /// Se produce cuando la banda cubierta por la caja flotante cambia: el
    /// shell actualiza la zona segura del editor con ella.
    /// </summary>
    public event EventHandler? CoveredBandChanged;

    /// <summary>
    /// Indica que la caja flotante está anclada en la parte inferior de la
    /// ventana. El editor puede invertir el anclaje cuando la línea
    /// inspeccionada no cabe en la zona segura.
    /// </summary>
    public bool IsAnchoredBottom { get; private set; }

    /// <summary>Altura de la banda cubierta en la parte superior del viewport.</summary>
    public double CoveredTopHeight { get; private set; }

    /// <summary>Altura de la banda cubierta en la parte inferior del viewport.</summary>
    public double CoveredBottomHeight { get; private set; }

    /// <summary>Ventana temporal para reconocer el doble clic, en milisegundos.</summary>
    private const int DoubleClickWindowMs = 450;

    private bool _focusPending;
    private int _focusAttempts;
    private int _focusRestoreAttempts;
    private long _lastClickTimestamp;
    private IncidentsPaletteItem? _lastClickItem;

    private const int MaxDeferredFocusAttempts = 2;

    /// <summary>
    /// Tope de intentos para recuperar el foco después de que la tarjeta de
    /// detalle del diagnóstico se haya mostrado en el editor.
    /// </summary>
    private const int MaxFocusRestoreAttempts = 3;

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

    /// <summary>
    /// Invierte el anclaje de la caja flotante: si estaba arriba pasa abajo y
    /// al revés. Lo invoca el editor cuando la banda reservada impide
    /// colocar la línea inspeccionada en la zona segura.
    /// </summary>
    /// <returns><c>true</c> si el anclaje ha cambiado.</returns>
    public bool InvertAnchor()
    {
        if (!IsOpen)
        {
            return false;
        }

        IsAnchoredBottom = !IsAnchoredBottom;
        UpdateAnchorLayout();
        UpdateCoveredBand();

        return true;
    }

    /// <summary>
    /// Coloca la caja flotante en el borde superior o inferior del viewport
    /// según el anclaje vigente.
    /// </summary>
    private void UpdateAnchorLayout()
    {
        if (IsAnchoredBottom)
        {
            IncidentsBox.VerticalAlignment = VerticalAlignment.Bottom;
            IncidentsBox.Margin = new Thickness(0, 0, 0, 48);
        }
        else
        {
            IncidentsBox.VerticalAlignment = VerticalAlignment.Top;
            IncidentsBox.Margin = new Thickness(0, 48, 0, 0);
        }
    }

    /// <summary>
    /// Mide la banda del viewport cubierta por la caja flotante. El editor la
    /// usa como zona reservada: la línea inspeccionada nunca debe quedar
    /// debajo.
    /// </summary>
    private void UpdateCoveredBand()
    {
        double top = 0;
        double bottom = 0;

        if (IsOpen)
        {
            PaletteRoot.UpdateLayout();

            double rootHeight = PaletteRoot.ActualHeight;
            double boxTop = 0;

            try
            {
                GeneralTransform transform = IncidentsBox.TransformToVisual(PaletteRoot);
                Point point = transform.TransformPoint(new Point(0, 0));
                if (double.IsFinite(point.Y))
                {
                    boxTop = point.Y;
                }
            }
            catch
            {
                // El árbol visual todavía no está compuesto: se usa el
                // anclaje como aproximación.
                boxTop = 0;
            }

            if (IsAnchoredBottom)
            {
                bottom = Math.Max(0, rootHeight - boxTop);
            }
            else
            {
                top = Math.Max(0, boxTop + IncidentsBox.ActualHeight);
            }
        }

        if (Math.Abs(top - CoveredTopHeight) < 0.5 && Math.Abs(bottom - CoveredBottomHeight) < 0.5)
        {
            return;
        }

        CoveredTopHeight = top;
        CoveredBottomHeight = bottom;
        CoveredBandChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnPaletteRootSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateCoveredBand();

    private void OnIncidentsBoxSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateCoveredBand();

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

    /// <summary>
    /// Garantiza que el receptor de teclado de la lista conserve el foco tras
    /// una previsualización.
    /// <para>
    /// La tarjeta de detalle se muestra en un <c>Flyout</c> anclado en el
    /// editor: al abrirse puede|captionar el foco y las flechas dejarían de
    /// recorrer la lista. Por eso el foco se recupera en el dispatcher,
    /// después de que la tarjeta se haya mostrado.
    /// </para>
    /// </summary>
    private void EnsureListFocus()
    {
        if (!IsOpen)
        {
            return;
        }

        _focusRestoreAttempts = 0;
        ScheduleFocusRestore(DispatcherQueuePriority.Low);
    }

    /// <summary>
    /// Reintenta la recuperación del foco mientras el receptor de teclado no lo
    /// tenga, con un tope de intentos.
    /// </summary>
    private void ScheduleFocusRestore(DispatcherQueuePriority priority)
    {
        if (_focusRestoreAttempts >= MaxFocusRestoreAttempts)
        {
            return;
        }

        DispatcherQueue? queue = DispatcherQueue;
        if (queue is null)
        {
            return;
        }

        _focusRestoreAttempts++;

        queue.TryEnqueue(priority, () =>
        {
            if (!IsOpen || HasInputFocus())
            {
                return;
            }

            IncidentsFocusBox.Focus(FocusState.Programmatic);

            if (!HasInputFocus())
            {
                ScheduleFocusRestore(DispatcherQueuePriority.Low);
            }
        });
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
            control._lastClickItem = null;
            control.FocusInput();
            control.ScheduleSelectedPreview();
        }
        else
        {
            control.Closed?.Invoke(control, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Vuelve a previsualizar la incidencia activa cuando la paleta se abre:
    /// la banda reservada ya está aplicada, así que la línea debe quedar fuera
    /// de ella.
    /// </summary>
    private void ScheduleSelectedPreview()
    {
        DispatcherQueue? queue = DispatcherQueue;
        if (queue is null)
        {
            return;
        }

        queue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!IsOpen)
            {
                return;
            }

            IncidentsPaletteItem? item = SelectedItem ?? ItemsSource?.FirstOrDefault();
            if (item is null)
            {
                return;
            }

            ViewModel?.Preview(item);
            EnsureListFocus();
        });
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
        UpdateCoveredBand();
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

        if (selected is null || !IsOpen)
        {
            // Con la paleta cerrada solo se mantiene el resaltado: la
            // previsualización del editor tiene sentido únicamente con la
            // superficie visible.
            return;
        }

        BringSelectedIntoView(selected);

        // La previsualización sigue a la selección: el editor deja visible la
        // línea sin cerrar la paleta ni robarle el foco.
        ViewModel?.Preview(selected);

        // La tarjeta de detalle puede capturar el foco al abrirse: se
        // recupera para que las flechas sigan recorriendo la lista.
        EnsureListFocus();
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

    /// <summary>
    /// Pasar el ratón por una fila la selecciona y la previsualiza: el editor
    /// desplaza el documento para dejar la línea visible, sin cerrar la paleta.
    /// </summary>
    private void OnIncidentHover(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element &&
            element.DataContext is IncidentsPaletteItem item)
        {
            SelectedItem = item;
        }
    }

    /// <summary>
    /// Un clic previsualiza la incidencia sin cerrar la paleta; el doble clic
    /// la confirma (navega y cierra). El foco vuelve al receptor de teclado de
    /// la lista para que no se pierda nunca.
    /// </summary>
    private void OnIncidentClicked(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: IncidentsPaletteItem item })
        {
            return;
        }

        long now = Environment.TickCount64;
        bool isDoubleClick = ReferenceEquals(_lastClickItem, item) &&
            now - _lastClickTimestamp <= DoubleClickWindowMs;

        _lastClickItem = isDoubleClick ? null : item;
        _lastClickTimestamp = now;

        if (isDoubleClick)
        {
            ViewModel?.Execute(item);
            return;
        }

        SelectedItem = item;

        // Un clic sobre la fila ya activa vuelve a previsualizarla: la
        // previsualización no depende de que cambie la selección.
        ViewModel?.Preview(item);

        RestoreListFocus();
        EnsureListFocus();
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
