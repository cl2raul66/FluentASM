namespace FluentASM.Core.Execution;

/// <summary>
/// Fuente de verdad compartida de los argumentos de QEMU que usan el CLI
/// (<c>fluentasm boot-image --qemu</c>), el IDE (<c>QemuRunnerService</c>) y el
/// arnés de samples.
/// </summary>
/// <remarks>
/// <para>
/// <c>-cpu max</c> ejecuta con el modelo de CPU más completo que QEMU TCG emula
/// (BMI1/BMI2/AVX2…), que es el entorno de pruebas previsto para los verbos
/// gateados por el descriptor de CPU del <c>.fproj</c>. QEMU sigue siendo
/// herramienta de pruebas: la autoridad del lenguaje es la especificación de la
/// arquitectura, y los huecos del emulador se documentan sin recortar el lenguaje.
/// </para>
/// <para>
/// Se descartan deliberadamente <c>-machine q35</c> (ortogonal al ISA y arriesgado
/// con la imagen raw <c>if=ide</c>), <c>-m 4G</c> (imagen diminuta), <c>-smp 4</c>
/// (Fase 1 es de una CPU) y <c>-enable-kvm</c>/<c>-cpu host</c> (KVM es solo Linux
/// y ataría el target a la CPU del anfitrión, rompiendo la reproducibilidad byte a
/// byte). <c>-accel tcg</c> es el valor por defecto en Windows y no se fuerza para
/// no cambiar la plataforma probada en Linux.
/// </para>
/// </remarks>
public static class QemuRuntime
{
    /// <summary>Opción de modelo de CPU.</summary>
    public const string CpuOption = "-cpu";

    /// <summary>Modelo 'max': la CPU más completa que QEMU TCG emula.</summary>
    public const string CpuValue = "max";

    /// <summary>Argumentos de CPU para <c>ArgumentList</c>/<c>ProcessStartInfo</c>.</summary>
    public static IReadOnlyList<string> CpuArguments { get; } = [CpuOption, CpuValue];

    /// <summary>Forma de línea de comandos para impresión y servicios de shell.</summary>
    public const string CpuCommandLine = CpuOption + " " + CpuValue;
}