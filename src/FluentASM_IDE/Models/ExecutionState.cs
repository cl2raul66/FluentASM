namespace FluentASM_IDE.Models;

/// <summary>
/// Estado del intento de ejecución del proyecto actual que muestra el
/// <c>StatusDock</c>.
/// <para>
/// La ejecución es independiente de la compilación: un proyecto puede compilar
/// correctamente y aun así fallar al empaquetar la <c>.img</c> o al lanzar
/// QEMU. <see cref="Launched"/> solo indica que la consola externa aceptó el
/// lanzamiento; no demuestra que el kernel haya arrancado ni terminado.
/// </para>
/// </summary>
public enum ExecutionState
{
    /// <summary>No se ha intentado ejecutar el proyecto actual en esta sesión.</summary>
    NotRun,

    /// <summary>Hay una ejecución en preparación, compilación, empaquetado o lanzamiento.</summary>
    Running,

    /// <summary>La consola externa aceptó el lanzamiento de QEMU.</summary>
    Launched,

    /// <summary>El intento de ejecución falló antes o durante el lanzamiento.</summary>
    Failed
}
