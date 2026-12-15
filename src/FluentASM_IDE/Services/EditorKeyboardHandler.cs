using FluentASM_IDE.Models;
using FluentASM_IDE.Common.Services;
using FluentASM_IDE.Editing;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace FluentASM_IDE.Services;

/// <summary>
/// Maneja atajos de teclado y navegación del editor, desacoplando la lógica de
/// la vista del editor.
/// </summary>
internal sealed class EditorKeyboardHandler
{
    private readonly RichEditBox _editor;
    private readonly IEditorViewModel _vm;
    private readonly ICodeEditor _codeEditor;

    public EditorKeyboardHandler(RichEditBox editor, IEditorViewModel vm, ICodeEditor codeEditor)
    {
        _editor = editor;
        _vm = vm;
        _codeEditor = codeEditor;
    }

    public void OnKeyDown(KeyRoutedEventArgs e)
    {
        bool isCtrl = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                       CoreVirtualKeyStates.Down) != 0;
        bool isShift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) &
                        CoreVirtualKeyStates.Down) != 0;

        // Enter y Tab se atienden en PreviewKeyDown (evento de túnel) para que
        // el RichEditBox no los consuma antes. Aquí solo quedan los atajos
        // que no compiten con la edición nativa.
        if (isCtrl && isShift && e.Key == VirtualKey.O)
        {
            e.Handled = true;
            _vm.RequestShellCommand(ShellCommands.Symbols);
        }
    }

    /// <summary>
    /// Atiende las teclas de edición que el editor debe procesar antes que el
    /// control nativo. Devuelve <c>true</c> si la pulsación quedó atendida.
    /// </summary>
    public bool TryHandleEditingKey(KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Tab)
        {
            e.Handled = true;
            _editor.Document.Selection.TypeText(IndentUnit);
            return true;
        }

        if (e.Key == VirtualKey.Enter)
        {
            // La Capa A es la única responsable de los saltos de línea.
            e.Handled = true;
            HandleEnterKey();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Unidad de indentación efectiva resuelta por la Capa B; si el documento
    /// aún no está sincronizado se usa el valor del repositorio (4 espacios).
    /// </summary>
    private string IndentUnit
    {
        get
        {
            string unit = _vm.IndentationUnit;
            return string.IsNullOrEmpty(unit) ? "    " : unit;
        }
    }

    private void HandleEnterKey()
    {
        _codeEditor.IndentUnit = IndentUnit;

        if (EnterAssist.TryHandle(_codeEditor))
        {
            return;
        }

        // Respaldo: si el editor está aplicando un cambio propio, se conserva
        // el comportamiento nativo de un salto simple.
        _editor.Document.Selection.TypeText("\n");
    }

}




