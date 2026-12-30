using System;
using System.Threading;
using FluentASM_IDE.Common.Services;
using FluentASM_IDE.Controls;
using FluentASM_IDE.Models;
using FluentASM.Lsp.Protocol;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace FluentASM_IDE.Services;

/// <summary>
/// Gestiona el hover de símbolos del LSP sobre el editor de código.
/// Al posar el cursor sobre un registro, verbo, bandera, rutina, dato o
/// cualquier elemento del lenguaje, muestra una tarjeta Flyout con su
/// documentación, firma y metadatos.
/// </summary>
/// <remarks>
/// Si la posición está dentro de un diagnóstico (error/advertencia), prioriza
/// el flyout del diagnóstico (gestionado por <see cref="DiagnosticAdorner"/>)
/// y no muestra el hover del LSP.
/// </remarks>
public sealed class HoverService
{
    private const double HoverMoveTolerance = 3.0;

    private readonly RichEditBox _editor;
    private readonly IEditorViewModel _vm;
    private readonly Flyout _flyout;
    private readonly StackPanel _flyoutContent;
    private readonly TextBlock _fallbackText;
    private readonly DispatcherTimer _hoverTimer;
    private Point _lastPointerPosition;
    private bool _hasUserInteracted;

    public HoverService(RichEditBox editor, IEditorViewModel vm)
    {
        _editor = editor;
        _vm = vm;

        _fallbackText = new TextBlock
        {
            FontFamily = (FontFamily)Application.Current.Resources["CodeFontFamily"],
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (SolidColorBrush)Application.Current.Resources["OnSurfaceBrush"]
        };

        _flyoutContent = new StackPanel
        {
            MaxWidth = 420,
            Spacing = 6
        };

        var background = new Border
        {
            Background = (SolidColorBrush)Application.Current.Resources["CardBackgroundBrush"],
            BorderBrush = (SolidColorBrush)Application.Current.Resources["CardBorderBrush"],
            BorderThickness = new Thickness(1, 1, 1, 1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12, 14, 12),
            Child = _flyoutContent
        };

        _flyout = new Flyout
        {
            Content = background,
            Placement = FlyoutPlacementMode.Top,
            ShowMode = FlyoutShowMode.Transient
        };

        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            ShowHoverAt(_lastPointerPosition);
        };

        // Solo activar hover tras interacción real del usuario (foco o clic).
        _editor.GotFocus += (_, _) => _hasUserInteracted = true;
        _editor.PointerPressed += (_, _) => _hasUserInteracted = true;
    }

    /// <summary>
    /// Llama desde <see cref="RichEditBox.PointerMoved"/> para iniciar el temporizador
    /// de hover y mostrar la documentación del símbolo bajo el cursor.
    /// </summary>
    public void OnPointerMoved(Point position)
    {
        if (!_hasUserInteracted) return;

        // Si el temporizador ya está contando y el puntero apenas se movió,
        // no se reinicia: así el temblor del ratón no impide que aparezca.
        if (_hoverTimer.IsEnabled && Distance(_lastPointerPosition, position) < HoverMoveTolerance)
        {
            return;
        }

        _lastPointerPosition = position;
        _hoverTimer.Stop();
        HideFlyout();
        _hoverTimer.Start();
    }

    private static double Distance(Point a, Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Oculta el flyout de hover (llamar desde <see cref="RichEditBox.PointerExited"/>).
    /// </summary>
    public void OnPointerExited()
    {
        _hoverTimer.Stop();
        HideFlyout();
    }

    private void ShowHoverAt(Point position)
    {
        if (!_hasUserInteracted) return;

        _editor.Document.GetText(TextGetOptions.None, out string editorText);
        if (string.IsNullOrEmpty(editorText))
        {
            HideFlyout();
            return;
        }

        string normalized = DocumentText.Normalize(editorText);

        int offset = EditorHitTesting.GetOffset(_editor, position, _vm.ScrollOffset);
        if (offset < 0 || offset >= editorText.Length)
        {
            HideFlyout();
            return;
        }

        // PRIORIDAD: Si hay un diagnóstico en esta posición, NO mostrar hover LSP.
        // El DiagnosticAdorner ya muestra su propio flyout para diagnósticos.
        if (HasDiagnosticAtOffset(editorText, offset))
        {
            HideFlyout();
            return;
        }

        // Convertir a coordenadas LSP.
        int normalizedOffset = Math.Min(
            DocumentText.ToNormalizedOffset(editorText, offset),
            normalized.Length);
        var (line, character) = DocumentText.ToLineCharacter(normalized, normalizedOffset);

        // Obtener el hover del LSP (método síncrono).
        Hover? hover;
        try
        {
            hover = _vm.LspServer.GetHover(_vm.DocumentUri, new Position(line, character));
        }
        catch
        {
            hover = null;
        }

        if (hover is null || string.IsNullOrWhiteSpace(hover.Contents?.Value))
        {
            HideFlyout();
            return;
        }

        RenderHover(hover);

        _flyout.ShowAt(_editor, new FlyoutShowOptions
        {
            Placement = FlyoutPlacementMode.Top,
            Position = new Point(Math.Max(0, position.X), Math.Max(0, position.Y)),
        });
    }

    /// <summary>
    /// Dibuja la tarjeta estilo Visual Studio Community desde <see cref="FdocCard"/>
    /// sin interpretar Markdown en la IDE. Los campos vacíos se omiten (Decisión 0033).
    /// </summary>
    private void RenderHover(Hover hover)
    {
        _flyoutContent.Children.Clear();

        FdocCard? card = hover.Fdoc;
        if (card is null)
        {
            _fallbackText.Text = hover.Contents.Value;
            _flyoutContent.Children.Add(_fallbackText);
            return;
        }

        var primaryBrush = (SolidColorBrush)Application.Current.Resources["PrimaryBrush"];
        var textBrush = (SolidColorBrush)Application.Current.Resources["OnSurfaceBrush"];
        var mutedBrush = (SolidColorBrush)Application.Current.Resources["OnSurfaceVariantBrush"];
        var accentBrush = (SolidColorBrush)Application.Current.Resources["AccentFillBrush"];
        var codeFont = (FontFamily)Application.Current.Resources["CodeFontFamily"];
        var uiFont = (FontFamily)Application.Current.Resources["UIFontFamily"];

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(new FluentIconView
        {
            Icon = CompletionCategory.IconFor(card.Category),
            Size = 16,
            Foreground = primaryBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        header.Children.Add(new TextBlock
        {
            Text = card.Category,
            FontFamily = uiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = mutedBrush,
            VerticalAlignment = VerticalAlignment.Center
        });
        _flyoutContent.Children.Add(header);

        string signature = ExtractSignature(hover.Contents.Value) ?? card.Key;
        _flyoutContent.Children.Add(new TextBlock
        {
            Text = signature,
            FontFamily = codeFont,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = primaryBrush,
            TextWrapping = TextWrapping.Wrap
        });

        if (!string.IsNullOrWhiteSpace(card.Summary))
        {
            _flyoutContent.Children.Add(new TextBlock
            {
                Text = card.Summary,
                FontFamily = uiFont,
                FontSize = 12,
                Foreground = textBrush,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17
            });
        }

        AddSection(card.PhysicsLabel, card.Physics, uiFont, uiFont, mutedBrush, textBrush, codeBlock: false);
        AddSection(card.SyntaxLabel, card.Syntax, uiFont, codeFont, mutedBrush, textBrush, codeBlock: true);
        AddListSection(card.ExamplesLabel, card.Examples, uiFont, codeFont, mutedBrush, textBrush, accentBrush, linkStyle: false);
        AddListSection(card.SeeAlsoLabel, card.SeeAlso, uiFont, codeFont, mutedBrush, primaryBrush, accentBrush, linkStyle: true);
        AddOperationRows(hover.Metadata, card.Category, uiFont, codeFont, mutedBrush, textBrush);
    }

    /// <summary>Extrae la firma de la primera línea Markdown (<c>**firma**</c>) sin parsear el resto.</summary>
    private static string? ExtractSignature(string markdown)
    {
        string firstLine = markdown.Split('\n', 2)[0].Trim();
        if (firstLine.StartsWith("**", StringComparison.Ordinal))
        {
            int end = firstLine.IndexOf("**", 2, StringComparison.Ordinal);
            if (end > 2)
            {
                return firstLine[2..end];
            }
        }

        return null;
    }

    private void AddSection(
        string? label,
        string? value,
        FontFamily labelFont,
        FontFamily valueFont,
        SolidColorBrush mutedBrush,
        SolidColorBrush textBrush,
        bool codeBlock)
    {
        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var section = new StackPanel { Spacing = 3 };
        section.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = labelFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = mutedBrush
        });

        var valueText = new TextBlock
        {
            Text = value,
            FontFamily = valueFont,
            FontSize = 11.5,
            Foreground = textBrush,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 16
        };

        if (codeBlock)
        {
            section.Children.Add(new Border
            {
                Background = (SolidColorBrush)Application.Current.Resources["SurfaceContainerLowBrush"],
                BorderBrush = (SolidColorBrush)Application.Current.Resources["CardBorderBrush"],
                BorderThickness = new Thickness(1, 1, 1, 1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5),
                Child = valueText
            });
        }
        else
        {
            section.Children.Add(valueText);
        }

        _flyoutContent.Children.Add(section);
    }

    private void AddListSection(
        string? label,
        IReadOnlyList<string>? items,
        FontFamily labelFont,
        FontFamily itemFont,
        SolidColorBrush mutedBrush,
        SolidColorBrush itemBrush,
        SolidColorBrush accentBrush,
        bool linkStyle)
    {
        if (string.IsNullOrWhiteSpace(label) || items is null || items.Count == 0)
        {
            return;
        }

        var section = new StackPanel { Spacing = 3 };
        section.Children.Add(new TextBlock
        {
            Text = label,
            FontFamily = labelFont,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = mutedBrush
        });

        bool hasItem = false;
        foreach (string item in items)
        {
            if (string.IsNullOrWhiteSpace(item))
            {
                continue;
            }

            hasItem = true;
            var text = new TextBlock
            {
                Text = item,
                FontFamily = itemFont,
                FontSize = 10.5,
                Foreground = itemBrush,
                FontStyle = linkStyle ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
                TextWrapping = TextWrapping.Wrap
            };

            if (linkStyle)
            {
                section.Children.Add(text);
            }
            else
            {
                section.Children.Add(new Border
                {
                    BorderBrush = accentBrush,
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 1, 0, 1),
                    Child = text
                });
            }
        }

        if (hasItem)
        {
            _flyoutContent.Children.Add(section);
        }
    }

    /// <summary>Filas compactas de operación, solo para verbos/rutinas y solo con valor (Decisión 0033).</summary>
    private void AddOperationRows(
        FluentItemMetadata? metadata,
        string category,
        FontFamily labelFont,
        FontFamily valueFont,
        SolidColorBrush mutedBrush,
        SolidColorBrush textBrush)
    {
        if (metadata is null || category != "Verbos")
        {
            return;
        }

        var rows = new StackPanel { Spacing = 3 };
        AddRow("Entradas:", metadata.Inputs);
        AddRow("Modifica:", metadata.Modifies);
        AddRow("Retorna:", string.Equals(metadata.Returns, "void", StringComparison.OrdinalIgnoreCase) ? string.Empty : metadata.Returns);
        AddRow("Banderas:", metadata.FlagsAffected);

        if (rows.Children.Count == 0)
        {
            return;
        }

        _flyoutContent.Children.Add(new Border { Height = 1, Background = (SolidColorBrush)Application.Current.Resources["CardBorderBrush"] });
        _flyoutContent.Children.Add(rows);

        void AddRow(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value) ||
                string.Equals(value.Trim(), "Ninguno", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value.Trim(), "Ninguna", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(new TextBlock
            {
                Text = label,
                FontFamily = labelFont,
                FontSize = 10.5,
                Foreground = mutedBrush
            });
            row.Children.Add(new TextBlock
            {
                Text = value,
                FontFamily = valueFont,
                FontSize = 10.5,
                Foreground = textBrush,
                TextWrapping = TextWrapping.Wrap
            });
            rows.Children.Add(row);
        }
    }

    private bool HasDiagnosticAtOffset(string editorText, int offset)
    {
        foreach (var diag in _vm.Diagnostics)
        {
            int start = DocumentText.ToEditorOffset(editorText, diag.Line - 1, diag.Column - 1);
            int end = DocumentText.ToEditorOffset(editorText, diag.EndLine - 1, diag.EndColumn - 1);
            if (end <= start) end = Math.Min(start + 1, editorText.Length);
            if (offset >= start && offset < end) return true;
        }
        return false;
    }

    private void HideFlyout()
    {
        _hoverTimer.Stop();
        if (_flyout.IsOpen) _flyout.Hide();
    }
}
