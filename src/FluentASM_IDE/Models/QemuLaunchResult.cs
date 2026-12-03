namespace FluentASM_IDE.Models;

/// <summary>
/// Resultado de intentar lanzar QEMU para una imagen de arranque.
/// </summary>
public enum QemuLaunchOutcome
{
    /// <summary>El proceso de consola aceptó el lanzamiento.</summary>
    Succeeded,

    /// <summary>No se encontró <c>qemu-system-x86_64.exe</c>.</summary>
    NotFound,

    /// <summary>El ejecutable se encontró, pero el proceso no pudo iniciarse.</summary>
    StartFailed
}

/// <summary>
/// Resultado de un intento de lanzamiento, con la ruta resuelta de QEMU y un
/// mensaje apto para la barra de estado.
/// </summary>
/// <param name="Outcome">Resultado del intento.</param>
/// <param name="QemuPath">Ruta del ejecutable encontrado, o <see langword="null"/>.</param>
/// <param name="ImagePath">Ruta absoluta de la imagen que se intentó arrancar.</param>
/// <param name="ErrorMessage">Motivo del fallo, o <see langword="null"/> si se lanzó.</param>
public sealed record QemuLaunchResult(
    QemuLaunchOutcome Outcome,
    string? QemuPath,
    string ImagePath,
    string? ErrorMessage)
{
    /// <summary>Indica si la consola externa aceptó el lanzamiento.</summary>
    public bool Succeeded => Outcome == QemuLaunchOutcome.Succeeded;

    /// <summary>Crea un resultado para un QEMU no encontrado.</summary>
    public static QemuLaunchResult NotFound(string imagePath) =>
        new(QemuLaunchOutcome.NotFound, null, imagePath, null);

    /// <summary>Crea un resultado para un fallo de inicio del proceso.</summary>
    public static QemuLaunchResult StartFailed(
        string qemuPath,
        string imagePath,
        string message) =>
        new(QemuLaunchOutcome.StartFailed, qemuPath, imagePath, message);

    /// <summary>Crea un resultado de lanzamiento aceptado.</summary>
    public static QemuLaunchResult Launched(string qemuPath, string imagePath) =>
        new(QemuLaunchOutcome.Succeeded, qemuPath, imagePath, null);
}
