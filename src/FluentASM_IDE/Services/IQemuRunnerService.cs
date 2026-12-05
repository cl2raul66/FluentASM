using FluentASM_IDE.Models;

namespace FluentASM_IDE.Services;

/// <summary>
/// Lanza una imagen de arranque en QEMU dentro de una consola externa.
/// </summary>
public interface IQemuRunnerService
{
    /// <summary>
    /// Busca <c>qemu-system-x86_64.exe</c> y abre una consola con la imagen
    /// indicada.
    /// </summary>
    /// <param name="imagePath">Ruta absoluta o relativa de la <c>.img</c>.</param>
    /// <returns>Resultado del intento, sin lanzar excepciones de E/S esperadas.</returns>
    QemuLaunchResult Launch(string imagePath);
}
