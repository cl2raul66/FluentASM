using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using FluentASM_IDE.Models;
using FluentASM.Lsp.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FluentASM_IDE.Controls;

public sealed partial class IntelliSenseOverlay : UserControl
{
    private const string AllCategoryKey = "\u0000all";

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(ObservableCollection<CompletionItem>), typeof(IntelliSenseOverlay),
            new PropertyMetadata(null, OnItemsSourceChangedStatic));

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(CompletionItem), typeof(IntelliSenseOverlay),
            new PropertyMetadata(null, OnSelectedItemChangedStatic));

    public static readonly DependencyProperty ContextTextProperty =
        DependencyProperty.Register(nameof(ContextText), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty, OnContextTextChangedStatic));

    public static readonly DependencyProperty ContextVisibilityProperty =
        DependencyProperty.Register(nameof(ContextVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty QuickInfoVisibilityProperty =
        DependencyProperty.Register(nameof(QuickInfoVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty DetailVisibilityProperty =
        DependencyProperty.Register(nameof(DetailVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty DocumentationTextVisibilityProperty =
        DependencyProperty.Register(nameof(DocumentationTextVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty OperationDetailsVisibilityProperty =
        DependencyProperty.Register(nameof(OperationDetailsVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty InputsVisibilityProperty =
        DependencyProperty.Register(nameof(InputsVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty ModifiesVisibilityProperty =
        DependencyProperty.Register(nameof(ModifiesVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty ReturnsVisibilityProperty =
        DependencyProperty.Register(nameof(ReturnsVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty FlagsVisibilityProperty =
        DependencyProperty.Register(nameof(FlagsVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty SelectedSignatureProperty =
        DependencyProperty.Register(nameof(SelectedSignature), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedDetailProperty =
        DependencyProperty.Register(nameof(SelectedDetail), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedDocumentationProperty =
        DependencyProperty.Register(nameof(SelectedDocumentation), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedInputsProperty =
        DependencyProperty.Register(nameof(SelectedInputs), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedModifiesProperty =
        DependencyProperty.Register(nameof(SelectedModifies), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedReturnsProperty =
        DependencyProperty.Register(nameof(SelectedReturns), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedFlagsProperty =
        DependencyProperty.Register(nameof(SelectedFlags), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedSummaryProperty =
        DependencyProperty.Register(nameof(SelectedSummary), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedCategoryProperty =
        DependencyProperty.Register(nameof(SelectedCategory), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedIconProperty =
        DependencyProperty.Register(nameof(SelectedIcon), typeof(FluentIconKind), typeof(IntelliSenseOverlay),
            new PropertyMetadata(FluentIconKind.Code));

    public static readonly DependencyProperty SummaryVisibilityProperty =
        DependencyProperty.Register(nameof(SummaryVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty PhysicsVisibilityProperty =
        DependencyProperty.Register(nameof(PhysicsVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty SyntaxVisibilityProperty =
        DependencyProperty.Register(nameof(SyntaxVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty ExamplesVisibilityProperty =
        DependencyProperty.Register(nameof(ExamplesVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty SeeAlsoVisibilityProperty =
        DependencyProperty.Register(nameof(SeeAlsoVisibility), typeof(Visibility), typeof(IntelliSenseOverlay),
            new PropertyMetadata(Visibility.Collapsed));

    public static readonly DependencyProperty SelectedPhysicsProperty =
        DependencyProperty.Register(nameof(SelectedPhysics), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedPhysicsLabelProperty =
        DependencyProperty.Register(nameof(SelectedPhysicsLabel), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedSyntaxProperty =
        DependencyProperty.Register(nameof(SelectedSyntax), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedSyntaxLabelProperty =
        DependencyProperty.Register(nameof(SelectedSyntaxLabel), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedExamplesLabelProperty =
        DependencyProperty.Register(nameof(SelectedExamplesLabel), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty SelectedSeeAlsoLabelProperty =
        DependencyProperty.Register(nameof(SelectedSeeAlsoLabel), typeof(string), typeof(IntelliSenseOverlay),
            new PropertyMetadata(string.Empty));

    public ObservableCollection<CompletionItem>? ItemsSource
    {
        get => (ObservableCollection<CompletionItem>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public CompletionItem? SelectedItem
    {
        get => (CompletionItem?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string ContextText
    {
        get => (string)GetValue(ContextTextProperty);
        set => SetValue(ContextTextProperty, value);
    }

    public Visibility ContextVisibility
    {
        get => (Visibility)GetValue(ContextVisibilityProperty);
        private set => SetValue(ContextVisibilityProperty, value);
    }

    public Visibility QuickInfoVisibility
    {
        get => (Visibility)GetValue(QuickInfoVisibilityProperty);
        private set => SetValue(QuickInfoVisibilityProperty, value);
    }

    public Visibility DetailVisibility
    {
        get => (Visibility)GetValue(DetailVisibilityProperty);
        private set => SetValue(DetailVisibilityProperty, value);
    }

    public Visibility DocumentationTextVisibility
    {
        get => (Visibility)GetValue(DocumentationTextVisibilityProperty);
        private set => SetValue(DocumentationTextVisibilityProperty, value);
    }

    public Visibility OperationDetailsVisibility
    {
        get => (Visibility)GetValue(OperationDetailsVisibilityProperty);
        private set => SetValue(OperationDetailsVisibilityProperty, value);
    }

    public Visibility InputsVisibility
    {
        get => (Visibility)GetValue(InputsVisibilityProperty);
        private set => SetValue(InputsVisibilityProperty, value);
    }

    public Visibility ModifiesVisibility
    {
        get => (Visibility)GetValue(ModifiesVisibilityProperty);
        private set => SetValue(ModifiesVisibilityProperty, value);
    }

    public Visibility ReturnsVisibility
    {
        get => (Visibility)GetValue(ReturnsVisibilityProperty);
        private set => SetValue(ReturnsVisibilityProperty, value);
    }

    public Visibility FlagsVisibility
    {
        get => (Visibility)GetValue(FlagsVisibilityProperty);
        private set => SetValue(FlagsVisibilityProperty, value);
    }

    public string SelectedSignature
    {
        get => (string)GetValue(SelectedSignatureProperty);
        private set => SetValue(SelectedSignatureProperty, value);
    }

    public string SelectedDetail
    {
        get => (string)GetValue(SelectedDetailProperty);
        private set => SetValue(SelectedDetailProperty, value);
    }

    public string SelectedDocumentation
    {
        get => (string)GetValue(SelectedDocumentationProperty);
        private set => SetValue(SelectedDocumentationProperty, value);
    }

    public string SelectedInputs
    {
        get => (string)GetValue(SelectedInputsProperty);
        private set => SetValue(SelectedInputsProperty, value);
    }

    public string SelectedModifies
    {
        get => (string)GetValue(SelectedModifiesProperty);
        private set => SetValue(SelectedModifiesProperty, value);
    }

    public string SelectedReturns
    {
        get => (string)GetValue(SelectedReturnsProperty);
        private set => SetValue(SelectedReturnsProperty, value);
    }

    public string SelectedFlags
    {
        get => (string)GetValue(SelectedFlagsProperty);
        private set => SetValue(SelectedFlagsProperty, value);
    }

    public string SelectedSummary
    {
        get => (string)GetValue(SelectedSummaryProperty);
        private set => SetValue(SelectedSummaryProperty, value);
    }

    public string SelectedCategory
    {
        get => (string)GetValue(SelectedCategoryProperty);
        private set => SetValue(SelectedCategoryProperty, value);
    }

    public FluentIconKind SelectedIcon
    {
        get => (FluentIconKind)GetValue(SelectedIconProperty);
        private set => SetValue(SelectedIconProperty, value);
    }

    public Visibility SummaryVisibility
    {
        get => (Visibility)GetValue(SummaryVisibilityProperty);
        private set => SetValue(SummaryVisibilityProperty, value);
    }

    public Visibility PhysicsVisibility
    {
        get => (Visibility)GetValue(PhysicsVisibilityProperty);
        private set => SetValue(PhysicsVisibilityProperty, value);
    }

    public Visibility SyntaxVisibility
    {
        get => (Visibility)GetValue(SyntaxVisibilityProperty);
        private set => SetValue(SyntaxVisibilityProperty, value);
    }

    public Visibility ExamplesVisibility
    {
        get => (Visibility)GetValue(ExamplesVisibilityProperty);
        private set => SetValue(ExamplesVisibilityProperty, value);
    }

    public Visibility SeeAlsoVisibility
    {
        get => (Visibility)GetValue(SeeAlsoVisibilityProperty);
        private set => SetValue(SeeAlsoVisibilityProperty, value);
    }

    public string SelectedPhysics
    {
        get => (string)GetValue(SelectedPhysicsProperty);
        private set => SetValue(SelectedPhysicsProperty, value);
    }

    public string SelectedPhysicsLabel
    {
        get => (string)GetValue(SelectedPhysicsLabelProperty);
        private set => SetValue(SelectedPhysicsLabelProperty, value);
    }

    public string SelectedSyntax
    {
        get => (string)GetValue(SelectedSyntaxProperty);
        private set => SetValue(SelectedSyntaxProperty, value);
    }

    public string SelectedSyntaxLabel
    {
        get => (string)GetValue(SelectedSyntaxLabelProperty);
        private set => SetValue(SelectedSyntaxLabelProperty, value);
    }

    public string SelectedExamplesLabel
    {
        get => (string)GetValue(SelectedExamplesLabelProperty);
        private set => SetValue(SelectedExamplesLabelProperty, value);
    }

    public string SelectedSeeAlsoLabel
    {
        get => (string)GetValue(SelectedSeeAlsoLabelProperty);
        private set => SetValue(SelectedSeeAlsoLabelProperty, value);
    }

    public ObservableCollection<CompletionItem> DisplayedItems { get; } = new();

    public ObservableCollection<CompletionCategory> Categories { get; } = new();

    public ObservableCollection<string> SelectedExamples { get; } = new();

    public ObservableCollection<string> SelectedSeeAlso { get; } = new();

    public string CurrentCategory { get; private set; } = AllCategoryKey;

    public event EventHandler<CompletionItem>? ItemCommitted;

    public IntelliSenseOverlay()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => RefreshTheme();
    }

    private static void OnItemsSourceChangedStatic(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not IntelliSenseOverlay control)
        {
            return;
        }

        if (e.OldValue is ObservableCollection<CompletionItem> oldCollection)
        {
            oldCollection.CollectionChanged -= control.OnItemsCollectionChanged;
        }

        if (e.NewValue is ObservableCollection<CompletionItem> newCollection)
        {
            newCollection.CollectionChanged += control.OnItemsCollectionChanged;
        }

        control.RefreshFilter();
    }

    private static void OnSelectedItemChangedStatic(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is IntelliSenseOverlay control)
        {
            control.OnSelectedItemChanged();
        }
    }

    private static void OnContextTextChangedStatic(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is IntelliSenseOverlay control)
        {
            control.ContextVisibility = string.IsNullOrWhiteSpace(control.ContextText)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshFilter();
    }

    public void SetCategory(string category)
    {
        CurrentCategory = category;
        RefreshFilter();
    }

    public void RefreshFilter()
    {
        IReadOnlyList<CompletionItem> source =
            (IReadOnlyList<CompletionItem>?)ItemsSource?.ToList() ?? Array.Empty<CompletionItem>();

        string[] categoryNames = source
            .Select(item => item.Category)
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(category => category, StringComparer.Ordinal)
            .ToArray();

        if (!categoryNames.Contains(CurrentCategory, StringComparer.Ordinal))
        {
            CurrentCategory = AllCategoryKey;
        }

        Categories.Clear();
        Categories.Add(new CompletionCategory(AllCategoryKey, "Todos")
        {
            IsActive = CurrentCategory == AllCategoryKey,
        });
        ILookup<string, CompletionItem> itemsByCategory = source.ToLookup(
            item => item.Category,
            StringComparer.Ordinal);
        foreach (string category in categoryNames)
        {
            LspIconVisual? visual = itemsByCategory[category].FirstOrDefault()?.Visual;
            Categories.Add(new CompletionCategory(category, category, visual)
            {
                IsActive = CurrentCategory == category,
            });
        }

        DisplayedItems.Clear();
        foreach (CompletionItem item in source)
        {
            if (CurrentCategory == AllCategoryKey ||
                string.Equals(item.Category, CurrentCategory, StringComparison.Ordinal))
            {
                DisplayedItems.Add(item);
            }
        }

        if (DisplayedItems.Count > 0)
        {
            Select(DisplayedItems[0]);
        }
        else
        {
            SelectedItem = null;
            UpdateDocumentation();
        }
    }

    public void SelectNext()
    {
        if (DisplayedItems.Count == 0)
        {
            return;
        }

        int index = SelectedItem is null ? -1 : DisplayedItems.IndexOf(SelectedItem);
        index = (index + 1) % DisplayedItems.Count;
        Select(DisplayedItems[index]);
    }

    public void SelectPrevious()
    {
        if (DisplayedItems.Count == 0)
        {
            return;
        }

        int index = SelectedItem is null ? 0 : DisplayedItems.IndexOf(SelectedItem);
        if (index < 0)
        {
            index = 0;
        }

        index = (index - 1 + DisplayedItems.Count) % DisplayedItems.Count;
        Select(DisplayedItems[index]);
    }

    public void CommitSelected()
    {
        CompletionItem? item = SelectedItem;
        if (item is null && DisplayedItems.Count > 0)
        {
            item = DisplayedItems[0];
            Select(item);
        }

        if (item is not null)
        {
            ItemCommitted?.Invoke(this, item);
        }
    }

    private void Select(CompletionItem item)
    {
        foreach (CompletionItem candidate in DisplayedItems)
        {
            candidate.IsSelected = ReferenceEquals(candidate, item);
        }

        SelectedItem = item;
        UpdateDocumentation();
        ScrollIntoView(item);
    }

    private void OnSelectedItemChanged()
    {
        if (ItemsSource is not null)
        {
            foreach (CompletionItem item in ItemsSource)
            {
                item.IsSelected = ReferenceEquals(item, SelectedItem);
            }
        }

        UpdateDocumentation();
        if (SelectedItem is not null)
        {
            ScrollIntoView(SelectedItem);
        }
    }

    private void UpdateDocumentation()
    {
        CompletionItem? item = SelectedItem;
        QuickInfoVisibility = item is not null && item.HasQuickInfo
            ? Visibility.Visible
            : Visibility.Collapsed;
        DetailVisibility = item?.DetailVisibility ?? Visibility.Collapsed;
        DocumentationTextVisibility = item?.DocumentationTextVisibility ?? Visibility.Collapsed;
        OperationDetailsVisibility = item?.OperationDetailsVisibility ?? Visibility.Collapsed;
        InputsVisibility = item?.InputsVisibility ?? Visibility.Collapsed;
        ModifiesVisibility = item?.ModifiesVisibility ?? Visibility.Collapsed;
        ReturnsVisibility = item?.ReturnsVisibility ?? Visibility.Collapsed;
        FlagsVisibility = item?.FlagsVisibility ?? Visibility.Collapsed;
        SelectedSignature = item?.Signature ?? string.Empty;
        SelectedDetail = item?.Detail ?? string.Empty;
        SelectedDocumentation = item?.Documentation ?? string.Empty;
        SelectedInputs = item?.Inputs ?? string.Empty;
        SelectedModifies = item?.Modifies ?? string.Empty;
        SelectedReturns = item?.Returns ?? string.Empty;
        SelectedFlags = item?.FlagsAffected ?? string.Empty;
        SelectedSummary = item?.SelectedSummary ?? string.Empty;
        SelectedCategory = item?.SelectedCategory ?? string.Empty;
        SelectedIcon = item?.SelectedIcon ?? FluentIconKind.Code;
        SummaryVisibility = item?.SummaryVisibility ?? Visibility.Collapsed;
        PhysicsVisibility = item?.PhysicsVisibility ?? Visibility.Collapsed;
        SyntaxVisibility = item?.SyntaxVisibility ?? Visibility.Collapsed;
        ExamplesVisibility = item?.ExamplesVisibility ?? Visibility.Collapsed;
        SeeAlsoVisibility = item?.SeeAlsoVisibility ?? Visibility.Collapsed;
        SelectedPhysics = item?.SelectedPhysics ?? string.Empty;
        SelectedPhysicsLabel = item?.SelectedPhysicsLabel ?? string.Empty;
        SelectedSyntax = item?.SelectedSyntax ?? string.Empty;
        SelectedSyntaxLabel = item?.SelectedSyntaxLabel ?? string.Empty;
        SelectedExamplesLabel = item?.SelectedExamplesLabel ?? string.Empty;
        SelectedSeeAlsoLabel = item?.SelectedSeeAlsoLabel ?? string.Empty;

        SelectedExamples.Clear();
        if (item?.SelectedExamples is { } examples)
        {
            foreach (string example in examples)
            {
                SelectedExamples.Add(example);
            }
        }

        SelectedSeeAlso.Clear();
        if (item?.SelectedSeeAlso is { } seeAlso)
        {
            foreach (string key in seeAlso)
            {
                SelectedSeeAlso.Add(key);
            }
        }
    }

    private void ScrollIntoView(CompletionItem item)
    {
        try
        {
            CompletionListView.UpdateLayout();
            CompletionListView.ScrollIntoView(item);
        }
        catch
        {
            // La lista todavía puede no estar cargada; se desplazará en la
            // siguiente navegación o cuando el overlay vuelva a mostrarse.
        }
    }

    private void OnOverlayEffectiveViewportChanged(
        FrameworkElement sender,
        EffectiveViewportChangedEventArgs e)
    {
        if (Visibility != Visibility.Visible || SelectedItem is null)
        {
            return;
        }

        // EffectiveViewportChanged se produce después del arrange y cuando
        // el control vuelve a tener viewport. Es el punto adecuado para
        // reintentar el scroll de una selección publicada mientras estaba
        // colapsado.
        UpdateLayout();
        ScrollIntoView(SelectedItem);
    }

    private void RefreshTheme()
    {
        foreach (CompletionCategory category in Categories)
        {
            category.RefreshTheme();
        }
    }

    private void OnItemPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is CompletionItem item)
        {
            Select(item);
        }
    }

    private void OnItemPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is CompletionItem item)
        {
            Select(item);
        }
    }

    private void OnItemTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is CompletionItem item)
        {
            Select(item);
            CommitSelected();
        }
    }

    private void OnFilterCategoryClicked(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element && element.DataContext is CompletionCategory category)
        {
            SetCategory(category.Key);
        }
    }
}
