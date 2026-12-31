using CommunityToolkit.Mvvm.ComponentModel;
using FluentASM.Lsp.Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentASM_IDE.Models;

public partial class CompletionItem : ObservableObject, ICompletionItem
{
    private static readonly Dictionary<string, SolidColorBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SolidColorBrush SelectedBrushDark = new(Color.FromArgb(50, 0, 157, 216));
    private static readonly SolidColorBrush SelectedBrushLight = new(Color.FromArgb(50, 0, 103, 192));
    private static readonly SolidColorBrush TransparentBrush = new(Color.FromArgb(0, 0, 0, 0));

    public static bool IsDarkTheme { get; set; } = true;

    public string Label { get; set; } = string.Empty;
    public string Kind { get; set; } = "method";
    public string Detail { get; set; } = string.Empty;
    public string Signature { get; set; } = string.Empty;
    public string Inputs { get; set; } = string.Empty;
    public string Modifies { get; set; } = string.Empty;
    public string Returns { get; set; } = string.Empty;
    public string FlagsAffected { get; set; } = string.Empty;
    public FluentIconKind Icon { get; set; } = FluentIconKind.Code;
    public string IconColorHex { get; set; } = "#60CDFF";
    public string Category { get; set; } = "Methods";
    public bool IsVerb { get; set; }
    public bool IsRoutine { get; set; }
    public bool HasSignature { get; set; }
    public string Documentation { get; set; } = string.Empty;
    public FdocCard? Fdoc { get; set; }
    public bool HasExplicitInsertText { get; set; }
    public string InsertText { get; set; } = string.Empty;
    public string FilterText { get; set; } = string.Empty;
    public string SortText { get; set; } = string.Empty;
    public LspRange? ReplaceRange { get; set; }
    public int? CaretOffset { get; set; }
    public InsertTextFormat InsertTextFormat { get; set; } = InsertTextFormat.PlainText;

    public static CompletionItem FromLsp(
        FluentASM.Lsp.Protocol.LspCompletionItem lsp,
        LspRange? replaceRange = null)
    {
        string category = lsp.Category ?? lsp.Metadata?.Category ?? lsp.Kind switch
        {
            FluentASM.Lsp.Protocol.CompletionItemKind.Method => "Verbos",
            FluentASM.Lsp.Protocol.CompletionItemKind.Variable or FluentASM.Lsp.Protocol.CompletionItemKind.Field => "Registros",
            FluentASM.Lsp.Protocol.CompletionItemKind.Function => "Rutinas",
            FluentASM.Lsp.Protocol.CompletionItemKind.Reference => "Etiquetas",
            FluentASM.Lsp.Protocol.CompletionItemKind.Keyword => "Directivas",
            _ => "Verbos"
        };

        // Un único catálogo de iconos (Fluent UI System Icons) asociado a la
        // categoría canónica entregada por el LSP (proposal-0048 §5).
        FluentIconKind icon = CompletionCategory.IconFor(category);

        string colorHex = category switch
        {
            "Verbos" => "#60CDFF",
            "Registros" => "#81CFFF",
            "Banderas" => "#FF9E9E",
            "Puertos" => "#9EE8C8",
            "Diagnósticos" => "#FFB454",
            "Flujo" => "#C4A8FF",
            "Magnitudes" => "#A4C9DE",
            "Contexto" => "#BDC8CF",
            "Directivas" => "#FFD4BE",
            "Legacy (prohibido)" => "#FF8080",
            _ => "#60CDFF"
        };

        bool isVerb = lsp.Kind == FluentASM.Lsp.Protocol.CompletionItemKind.Method;
        bool isRoutine = lsp.Kind == FluentASM.Lsp.Protocol.CompletionItemKind.Function;

        return new CompletionItem
        {
            Label = lsp.Label,
            Kind = lsp.Kind.ToString().ToLowerInvariant(),
            Detail = lsp.Detail ?? lsp.Metadata?.Description ?? string.Empty,
            InsertText = lsp.TextEdit?.NewText ?? lsp.InsertText ?? lsp.Label,
            HasExplicitInsertText = lsp.TextEdit is not null || lsp.InsertText is not null,
            FilterText = lsp.FilterText ?? lsp.Label,
            SortText = lsp.SortText ?? string.Empty,
            ReplaceRange = lsp.TextEdit?.Range ?? replaceRange,
            CaretOffset = lsp.CaretOffset,
            InsertTextFormat = lsp.InsertTextFormat,
            Signature = lsp.Metadata?.Signature ?? lsp.Label,
            Inputs = lsp.Metadata?.Inputs ?? string.Empty,
            Modifies = lsp.Metadata?.Modifies ?? string.Empty,
            Returns = lsp.Metadata?.Returns ?? string.Empty,
            FlagsAffected = lsp.Metadata?.FlagsAffected ?? string.Empty,
            Icon = icon,
            IconColorHex = colorHex,
            Category = category,
            Documentation = lsp.Documentation?.Value ?? string.Empty,
            Fdoc = lsp.Fdoc,
            IsVerb = isVerb,
            IsRoutine = isRoutine,
            HasSignature = lsp.Metadata is not null && !string.IsNullOrWhiteSpace(lsp.Metadata.Signature)
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ItemBackground))]
    [NotifyPropertyChangedFor(nameof(DocCardVisibility))]
    [NotifyPropertyChangedFor(nameof(SelectedBorderThickness))]
    public partial bool IsSelected { get; set; }

    public Thickness SelectedBorderThickness => IsSelected ? new Thickness(3, 0, 0, 0) : new Thickness(0);

    public SolidColorBrush ItemBackground => IsSelected ? (IsDarkTheme ? SelectedBrushDark : SelectedBrushLight) : TransparentBrush;

    public bool HasDocumentation =>
        !string.IsNullOrWhiteSpace(Detail) || !string.IsNullOrWhiteSpace(Documentation);

    public bool ShowsOperationDetails => IsVerb || IsRoutine;

    public Visibility DetailVisibility =>
        string.IsNullOrWhiteSpace(Detail) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Documentación libre de respaldo solo para ítems sin entrada fdoc.</summary>
    public Visibility DocumentationTextVisibility =>
        Fdoc is null && !string.IsNullOrWhiteSpace(Documentation)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility InputsVisibility =>
        ShowsOperationDetails && !string.IsNullOrWhiteSpace(Inputs)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility ModifiesVisibility =>
        ShowsOperationDetails && !string.IsNullOrWhiteSpace(Modifies)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility ReturnsVisibility =>
        ShowsOperationDetails &&
        !string.IsNullOrWhiteSpace(Returns) &&
        !(IsVerb && string.Equals(Returns.Trim(), "void", StringComparison.OrdinalIgnoreCase))
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility FlagsVisibility =>
        ShowsOperationDetails && !string.IsNullOrWhiteSpace(FlagsAffected)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility OperationDetailsVisibility =>
        InputsVisibility == Visibility.Visible ||
        ModifiesVisibility == Visibility.Visible ||
        ReturnsVisibility == Visibility.Visible ||
        FlagsVisibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;

    public bool HasOperationDetails => OperationDetailsVisibility == Visibility.Visible;

    public bool HasQuickInfo => HasSignature || HasDocumentation || HasOperationDetails;

    public Visibility DocCardVisibility => (IsSelected && HasQuickInfo) ? Visibility.Visible : Visibility.Collapsed;

    // Tarjeta visual estilo Visual Studio Community: cada sección proviene del
    // FdocCard estructurado entregado por el LSP (sin Markdown ni textos propios).
    public string SelectedSummary => Fdoc?.Summary ?? Detail;

    public string SelectedCategory => Fdoc?.Category ?? Category;

    public FluentIconKind SelectedIcon => CompletionCategory.IconFor(SelectedCategory);

    public Visibility SummaryVisibility =>
        !string.IsNullOrWhiteSpace(SelectedSummary) ? Visibility.Visible : Visibility.Collapsed;

    public string? SelectedPhysics => Fdoc?.Physics;
    public string SelectedPhysicsLabel => Fdoc?.PhysicsLabel ?? string.Empty;

    public Visibility PhysicsVisibility =>
        !string.IsNullOrWhiteSpace(SelectedPhysics) ? Visibility.Visible : Visibility.Collapsed;

    public string? SelectedSyntax => Fdoc?.Syntax;
    public string SelectedSyntaxLabel => Fdoc?.SyntaxLabel ?? string.Empty;

    public Visibility SyntaxVisibility =>
        !string.IsNullOrWhiteSpace(SelectedSyntax) ? Visibility.Visible : Visibility.Collapsed;

    public IReadOnlyList<string> SelectedExamples => Fdoc?.Examples ?? [];
    public string SelectedExamplesLabel => Fdoc?.ExamplesLabel ?? string.Empty;

    public Visibility ExamplesVisibility =>
        SelectedExamples.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public IReadOnlyList<string> SelectedSeeAlso => Fdoc?.SeeAlso ?? [];
    public string SelectedSeeAlsoLabel => Fdoc?.SeeAlsoLabel ?? string.Empty;

    public Visibility SeeAlsoVisibility =>
        SelectedSeeAlso.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(ItemBackground));
    }

    public SolidColorBrush IconBrush
    {
        get
        {
            
            if (BrushCache.TryGetValue(IconColorHex, out var cached))
                return cached;

            var hex = IconColorHex.TrimStart('#');
            byte a = 255;
            byte r = 96, g = 205, b = 255;
            try
            {
                if (hex.Length == 6)
                {
                    r = Convert.ToByte(hex.Substring(0, 2), 16);
                    g = Convert.ToByte(hex.Substring(2, 2), 16);
                    b = Convert.ToByte(hex.Substring(4, 2), 16);
                }
            }
            catch { }

            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            BrushCache[IconColorHex] = brush;
            return brush;
        }
    }
}














