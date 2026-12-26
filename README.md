# FluentASM

Ensamblador moderno, práctico y seguro con **sintaxis fluida (*type-state*)** y bloques. Traduce instrucciones legibles directamente a **código máquina nativo**: sin máquina virtual ni *runtime*.

> [!WARNING]
> FluentASM está en desarrollo activo y **no es estable**. La sintaxis, los formatos de proyecto, el CLI y el IDE pueden cambiar sin compatibilidad. No lo uses en producción ni como base de sistemas críticos. Se ofrece «tal cual», sin garantías; el uso es responsabilidad de quien lo usa, no de los mantenedores del repositorio. Consulta la licencia MIT para el detalle legal.

## Ejemplo mínimo

Este programa, disponible en `src/miCalculadoraCli/`, suma `10 + 20` y devuelve `30` en `gpr0`:

```fasm
// Proyecto: src/miCalculadoraCli/miCalculadoraCli.fproj
// Código:   src/miCalculadoraCli/sourcesCode.fasm

miCalculadoraCli
    .data(dt -> {
        dt.define<byte:8>(d -> d.id(numA).value(10))
        dt.define<byte:8>(d -> d.id(numB).value(20))
    })
    .execute(ex -> {
        ex.routines(rt -> {

            rt.define(d -> {
                d.id(main)
                d.returns(gpr0)
                d.run(() -> {
                    gpr1.copy(numA.value)
                    gpr2.copy(numB.value)
                    ipr.flowCall(c -> c.target(sumar).inputs(gpr1, gpr2).output(gpr0))
                    ipr.flowStackJump()
                })
            })

            rt.define(d -> {
                d.id(sumar)
                d.returns(gpr0)
                d.run((arg1<byte:8>, arg2<byte:8>) -> {
                    gpr0.copy(arg1)
                    (gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus arg2)
                    ipr.flowStackJump()
                })
            })

        })
    })
    .initialize()
```

## Inicio rápido

### Requisitos

| Herramienta | Para qué |
|---|---|
| [.NET SDK 10](https://dotnet.microsoft.com/download) o superior | Compilar el compilador y el IDE |
| [QEMU](https://www.qemu.org/download/) | Ejecutar imágenes x64 *bare metal* |
| NASM 2.16+ *(opcional)* | Contrastar los bytes generados por el codificador |

### 1. Compilar la solución

```powershell
dotnet build src/FluentASM.slnx -c Release
```

### 2. Ejecutar el ejemplo en memoria

```powershell
dotnet run --project src/FluentASM.Compiler -c Release -- run src/miCalculadoraCli/miCalculadoraCli.fproj
```

La salida debe incluir:

```text
gpr0 (RAX) = 30 (0x000000000000001E)
```

### 3. Generar la imagen `.x64`

```powershell
dotnet run --project src/FluentASM.Compiler -c Release -- build src/miCalculadoraCli/miCalculadoraCli.fproj
```

La imagen queda en `src/miCalculadoraCli/miCalculadoraCli.x64`.

### 4. Ver salida real en QEMU

`src/fSample/` es el proyecto pensado para QEMU: imprime por COM1 y ejercita datos, rutinas, bucle, aritmética, pila y puerto serie.

```powershell
dotnet run --project src/FluentASM.Compiler -c Release -- boot-image src/fSample/fSample.fproj
qemu-system-x86_64 -drive format=raw,file=src/fSample/fSample.img,if=ide -serial mon:stdio -display none -no-reboot
```

Salida esperada:

```text
FluentASM bare metal en QEMU
10 + 20 = 30
```

Para salir de QEMU pulsa `Ctrl+A` y luego `x`. Si `qemu-system-x86_64` no está en el `PATH`, usa la ruta completa del ejecutable, por ejemplo `"C:\Program Files\qemu\qemu-system-x86_64.exe"`. También puedes abrir `src/fSample/fSample.fproj` en el IDE y pulsar `F5`.

## Qué lo hace diferente

- **Sintaxis fluida y legible:** estructura *type-state* (`Proyecto` → `.data(...)` → `.execute(...)` → `.initialize()`) y bloques `{}` con una acción por línea.
- **Un único modelo físico:** todo se mide en `bit:N` y `byte:N`; no hay tipos abstractos como `int`, `float`, `string` o `struct`.
- **Sin código oculto:** sin máquina virtual ni *runtime*. El compilador valida anchos, banderas y contratos antes de emitir los bytes.
- **Bare metal x64:** genera imágenes planas ejecutables en QEMU, con la base preparada para incorporar más arquitecturas.

## Herramientas

- **IDE (`FluentASM_IDE`):** banco de trabajo de escritorio WinUI 3 para abrir, editar, compilar y ejecutar proyectos `.fproj` y `.fworkspace`, con IntelliSense, diagnósticos, paleta de incidencias, formato y ejecución en QEMU. Detalles en [src/FluentASM_IDE/README.md](src/FluentASM_IDE/README.md).
- **LSP (`FluentASM.Lsp`):** servicio de lenguaje reutilizable (`net10.0`, sin WinUI) que ofrece diagnósticos, resaltado, completado contextual, hover, símbolos, acciones rápidas y formato. Detalles en [src/FluentASM.Lsp/README.md](src/FluentASM.Lsp/README.md).

## Documentación

- [CONTRIBUTING.md](CONTRIBUTING.md) — requisitos, flujo de contribución, estructura del repositorio, versionado, roadmap y decisiones de diseño.
- [FLUENT_SYNTAX.md](FLUENT_SYNTAX.md) — sintaxis común, modelo `bit` / `byte` y contratos de llamada.
- [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md) — registros, direccionamiento y catálogo de instrucciones x64.
- [src/FluentASM_IDE/README.md](src/FluentASM_IDE/README.md) — IDE WinUI 3: requisitos, comandos, menú contextual del Explorador, estructura y validación.
- [src/FluentASM.Lsp/README.md](src/FluentASM.Lsp/README.md) — servicio de lenguaje: contratos, estructura y transporte.
- [src/fSample/README.md](src/fSample/README.md) — ejemplo integral para validar QEMU desde el IDE.

## Licencia

MIT. Ver [LICENSE](LICENSE).
