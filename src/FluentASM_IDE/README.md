# FluentASM_IDE

Banco de trabajo de escritorio (WinUI 3) para abrir, editar, compilar y ejecutar proyectos FluentASM. Consume el servicio de lenguaje (`ILanguageService`) *in-process* y no mantiene catálogos del lenguaje ni expresiones regulares propias.

> [!WARNING]
> FluentASM está en desarrollo activo y **no es estable**. La interfaz, los comandos y el formato de proyecto pueden cambiar sin compatibilidad.

## Requisitos

| Herramienta | Para qué |
|---|---|
| Windows 10 1809 (build 17763) o superior | Plataforma objetivo de WinUI 3 |
| [.NET SDK 10](https://dotnet.microsoft.com/download) | Compilar y publicar |
| [QEMU](https://www.qemu.org/download/) | Solo para ejecutar con `F5` / `/run` |

El proyecto fija `WindowsAppSDK 2.7.0`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection` y `Microsoft.Extensions.Logging.Debug` como dependencias NuGet; no hace falta instalarlas aparte.

## Compilar y ejecutar

```powershell
dotnet build src/FluentASM.slnx -c Release
```

Para ejecutarlo desplegado como MSIX:

```text
fluentasm-ide.exe "C:\ruta\miProyecto"
```

Para una publicación desempaquetada (`WindowsPackageType=None`), como la que generan los workflows de release:

```powershell
dotnet publish src/FluentASM_IDE/FluentASM_IDE.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:PublishSingleFile=false -p:PublishTrimmed=false -o release_out/ide
```

## Qué ofrece

- **Editor** con resaltado, subrayado de diagnósticos, emparejado automático e indentación asistida.
- **Asistencia del lenguaje** desde `FluentASM.Lsp`: IntelliSense con Quick Info, hover, contorno de símbolos, acciones rápidas y formato.
- **Paleta de incidencias** con errores y advertencias, navegación y correcciones rápidas.
- **Paleta de comandos** filtrada por contexto y con historial real.
- **Dock de estado** con edición, compilación y ejecución, y selector de proyecto/fuente.
- **Compilación y ejecución** de proyectos *bare metal* en QEMU.
- **Proyectos y espacios de trabajo**: `.fproj`, `.fasm` y `.fworkspace` multi-proyecto.

## Paleta de comandos

Se abre con `Ctrl+/`. Solo muestra los comandos aplicables al contexto actual (sin proyecto, documento o proyecto activo) y admite filtro por texto.

| Comando | Contexto | Descripción | Atajo |
|---|---|---|---|
| `/open` | Siempre | Abrir carpeta de proyecto o archivo `.fproj` / `.fasm` | `Ctrl+O` |
| `/events` | Siempre | Ver el registro de sucesos (incidentes internos, errores de mapeo, `FASM9xxx`) | — |
| `/statusdock-view` | Siempre | Alternar la vista del dock entre Normal y Compacta | — |
| `/save` | Documento | Guardar el archivo fuente actual | `Ctrl+S` |
| `/format` | Documento | Formatear el documento o la selección con el Pacto v1 | `Ctrl+K, Ctrl+D` / `Shift+Alt+F` |
| `/revalidate` | Documento | Volver a validar el documento con el LSP en memoria | — |
| `/outline` | Documento | Mostrar el outline de símbolos del documento | — |
| `/symbols` | Documento | Navegar a símbolo (datos, rutinas, etiquetas) | `Ctrl+Shift+O` |
| `/build` | Proyecto | Compilar el proyecto y generar la imagen `.x64` | `Ctrl+B` |
| `/run` | Proyecto | Compilar el proyecto y arrancarlo en QEMU | `F5` |

La paleta incluye además entradas de **Ayuda y Referencia** (registros, control de flujo, banderas de condición y sintaxis canónica) que no son comandos ejecutables y solo aparecen al escribir en el filtro.

## Atajos de edición

| Atajo | Acción |
|---|---|
| `Ctrl+Space` | Solicitar completado en el caret |
| `Ctrl+.` | Abrir la paleta de incidencias (errores y advertencias) |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Siguiente / anterior proyecto del workspace |
| `Ctrl+Z` / `Ctrl+Y` | Deshacer / rehacer |
| `Esc` | Cerrar IntelliSense, la paleta abierta o cancelar la edición |

En la paleta de incidencias, `Ctrl+Tab` alterna entre errores y advertencias; `↑`/`↓` o un clic previsualizan y `Enter` o doble clic navegan a la incidencia.

## Integración con el Explorador de Windows

`rsc/FluentASM-MenuContextual.ps1` registra la entrada **«Abrir con FluentASM IDE»** en el menú contextual de carpetas y del fondo de carpeta (claves `Directory\shell\FluentASM` y `Directory\Background\shell\FluentASM` en `HKCU`, sin permisos de administrador).

```powershell
# Instalar usando el alias del MSIX desplegado/instalado
.\rsc\FluentASM-MenuContextual.ps1 -i

# Instalar indicando un ejecutable concreto
.\rsc\FluentASM-MenuContextual.ps1 -i -path "C:\ruta\fluentasm-ide.exe"

# Desinstalar
.\rsc\FluentASM-MenuContextual.ps1 -u
```

Sin parámetros muestra un menú interactivo (`i` instalar, `u` desinstalar, `s` salir). Por defecto busca el alias de ejecución `fluentasm-ide.exe` que instala el MSIX; el `.exe` de compilación no sirve como lanzador porque no recibe la identidad de paquete que requiere WinUI 3. Para una publicación desempaquetada hay que pasar la ruta con `-path`.

## Estructura

```text
FluentASM_IDE/
  App.xaml(.cs), MainWindow, MainPage   → arranque, shell y contenedor DI
  Controls/                             → editor, overlays de IntelliSense, comandos e incidencias, StatusDock
  Editing/                              → EnterAssist, AutoPairAssist, aplicador de ediciones de texto
  Services/                             → build, proyecto, workspace, formato, hover, outline, ajustes, ventana, iconos
  ViewModels/                           → MainPage, Editor, StatusDock, CommandPalette, IncidentsPalette
  Models/                               → estados, resultados, comandos, ítems y catálogo de iconos
  Helpers/, Messaging/, Messages/, Converters/ → interoperabilidad nativa, mensajería y conversores XAML
  Assets/                               → iconos, logotipo y manifiesto de Fluent UI System Icons
```

La integración con el Explorador vive fuera del proyecto, en `rsc/FluentASM-MenuContextual.ps1`.

## Validación

1. `dotnet build src/FluentASM.slnx -c Release` debe terminar con 0 errores y 0 advertencias.
2. Si se tocan los iconos: `pwsh -File src/FluentASM_IDE/Assets/Icons/verify-fluent-icons.ps1`.
3. Prueba manual con `src/fSample/fSample.fproj`: abrir en el IDE y pulsar `F5` debe mostrar por COM1 `FluentASM bare metal en QEMU` y `10 + 20 = 30`.
4. Prueba manual con `src/myCalculator/myCalculator.fworkspace` para el flujo multi-proyecto.
5. Si se toca el menú contextual: instalar y desinstalar con `rsc/FluentASM-MenuContextual.ps1` sobre una carpeta de prueba.

## Estado y decisiones

La tarjeta de diagnóstico está deshabilitada temporalmente por la Decisión 0034; el subrayado y la paleta de incidencias siguen activos. El servicio de lenguaje se ejecuta actualmente *in-process*; la Fase 3A de `plan-0005-fase3-multiarquitectura.md` añade el host JSON-RPC por stdio manteniendo el cliente interno. Las decisiones de diseño vigentes están en `CONTRIBUTING.md`.

## Documentación relacionada

- [README raíz](../../README.md)
- [CONTRIBUTING.md](../../CONTRIBUTING.md)
- [FluentASM.Lsp](../FluentASM.Lsp/README.md)
- [FLUENT_SYNTAX.md](../../FLUENT_SYNTAX.md)
- [FLUENT_SYNTAX_X64.md](../../FLUENT_SYNTAX_X64.md)
- [src/fSample/README.md](../fSample/README.md)

## Licencia

MIT. Ver [LICENSE](../../LICENSE).
