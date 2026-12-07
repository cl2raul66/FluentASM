using FluentASM_IDE.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentASM_IDE.Services;

/// <summary>
/// Implementación de <see cref="IDialogService"/> basada en
/// <see cref="ContentDialog"/> sobre la ventana principal del IDE.
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly Func<Window?> _windowProvider;

    public DialogService(Func<Window?> windowProvider)
    {
        ArgumentNullException.ThrowIfNull(windowProvider);
        _windowProvider = windowProvider;
    }

    /// <inheritdoc />
    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmButtonText,
        string cancelButtonText)
    {
        Window? window = _windowProvider();
        if (window?.Content is not FrameworkElement root || root.XamlRoot is not { } xamlRoot)
        {
            return false;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = title,
            Content = message,
            PrimaryButtonText = confirmButtonText,
            CloseButtonText = cancelButtonText,
            DefaultButton = ContentDialogButton.Close
        };

        ContentDialogResult result = await dialog.ShowAsync();
        return result is ContentDialogResult.Primary;
    }

    /// <inheritdoc />
    public async Task ShowMessageAsync(string title, string message)
    {
        Window? window = _windowProvider();
        if (window?.Content is not FrameworkElement root || root.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = title,
            Content = message,
            CloseButtonText = "Cerrar",
            DefaultButton = ContentDialogButton.Close
        };

        await dialog.ShowAsync();
    }

    /// <inheritdoc />
    public async Task<SaveChangesChoice> ShowSaveChangesAsync(int documentCount)
    {
        Window? window = _windowProvider();
        if (window?.Content is not FrameworkElement root || root.XamlRoot is not { } xamlRoot)
        {
            return SaveChangesChoice.Cancel;
        }

        string message = documentCount == 1
            ? "Hay 1 documento con cambios sin guardar."
            : $"Hay {documentCount} documentos con cambios sin guardar.";

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = "Cambios sin guardar",
            Content = message,
            PrimaryButtonText = "Guardar todo",
            SecondaryButtonText = "No guardar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close
        };

        ContentDialogResult result = await dialog.ShowAsync();
        return result switch
        {
            ContentDialogResult.Primary => SaveChangesChoice.SaveAll,
            ContentDialogResult.Secondary => SaveChangesChoice.Discard,
            _ => SaveChangesChoice.Cancel
        };
    }
}
