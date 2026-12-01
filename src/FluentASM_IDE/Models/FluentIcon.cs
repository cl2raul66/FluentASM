namespace FluentASM_IDE.Models;

/// <summary>
/// Catálogo único de iconos del IDE.
/// <para>
/// Los glifos provienen de <c>FluentSystemIcons-Regular.ttf</c> (Microsoft
/// Fluent System Icons, licencia MIT) y están verificados contra el manifiesto
/// oficial <c>fonts/FluentSystemIcons-Regular.json</c> del commit
/// <c>a3de63245b4fa49c30e20d9838593a105affe774</c> del repositorio
/// <c>microsoft/fluentui-system-icons</c>.
/// </para>
/// <para>
/// El comentario de cada constante conserva el nombre oficial del icono: es
/// lo que permite auditar cada glifo con
/// <c>Assets/Fonts/verify-fluent-icons.ps1</c>. Ningún control ni ViewModel
/// debe escribir un punto de código suelto: se usa siempre esta tabla.
/// </para>
/// <para>
/// Se elige la variante oficial de 20 px porque todos los iconos del IDE se
/// dibujan entre 13 y 16 DIP; las variantes de 24 px están pensadas para
/// tamaños mayores y las de 16 px para pictogramas de 12 DIP o menos.
/// </para>
/// </summary>
public static class FluentIcon
{
    /// <summary>
    /// Nombre de la familia tipográfica de los iconos de Fluent System Icons.
    /// </summary>
    public const string FontFamilyName = "FluentSystemIcons-Regular";

    /// <summary>Error genérico: círculo con exclamación.</summary>
    public const string Error = "\uF3F1"; // ic_fluent_error_circle_20_regular

    /// <summary>Advertencia: triángulo con exclamación.</summary>
    public const string Warning = "\uF869"; // ic_fluent_warning_20_regular

    /// <summary>Información.</summary>
    public const string Info = "\uF4A3"; // ic_fluent_info_20_regular

    /// <summary>Formato de texto.</summary>
    public const string TextFormat = "\uF7BC"; // ic_fluent_text_clear_formatting_20_regular

    /// <summary>Código fuente.</summary>
    public const string Code = "\uF2EF"; // ic_fluent_code_20_regular

    /// <summary>Carpeta abierta: acción «abrir».</summary>
    public const string FolderOpen = "\uF42E"; // ic_fluent_folder_open_20_regular

    /// <summary>Guardar.</summary>
    public const string Save = "\uF67F"; // ic_fluent_save_20_regular

    /// <summary>Ejecutar.</summary>
    public const string Play = "\uF605"; // ic_fluent_play_20_regular

    /// <summary>Documento sin cambios.</summary>
    public const string Document = "\uF378"; // ic_fluent_document_20_regular

    /// <summary>Documento con cambios pendientes.</summary>
    public const string DocumentEdit = "\uF386"; // ic_fluent_document_edit_20_regular

    /// <summary>Lista con viñetas: esquema o estructura.</summary>
    public const string Outline = "\uF4ED"; // ic_fluent_list_20_regular

    /// <summary>Símbolos del documento.</summary>
    public const string Symbols = "\uEBE1"; // ic_fluent_symbols_20_regular

    /// <summary>Clave: palabra clave del lenguaje.</summary>
    public const string Keyword = "\uF4B6"; // ic_fluent_key_20_regular

    /// <summary>Referencia a otro símbolo.</summary>
    public const string Reference = "\uF4E4"; // ic_fluent_link_20_regular

    /// <summary>Variable entre llaves.</summary>
    public const string Variable = "\uE1D7"; // ic_fluent_braces_variable_20_regular

    /// <summary>Campo de texto.</summary>
    public const string Field = "\uF7DF"; // ic_fluent_text_field_20_regular

    /// <summary>Sincronización: revalidar el documento.</summary>
    public const string Sync = "\uF190"; // ic_fluent_arrow_sync_20_regular

    /// <summary>Registro de sucesos.</summary>
    public const string Timeline = "\uED83"; // ic_fluent_timeline_20_regular

    /// <summary>Banderas de condición.</summary>
    public const string Flag = "\uF40B"; // ic_fluent_flag_20_regular

    /// <summary>Control de flujo estructurado.</summary>
    public const string Branch = "\uE1D9"; // ic_fluent_branch_20_regular

    /// <summary>Declaración de datos.</summary>
    public const string Database = "\uE466"; // ic_fluent_database_20_regular

    /// <summary>Registro unificado de propósito general.</summary>
    public const string Register = "\uF462"; // ic_fluent_grid_20_regular

    /// <summary>Compilación correcta.</summary>
    public const string CheckmarkCircle = "\uF298"; // ic_fluent_checkmark_circle_20_regular
}
