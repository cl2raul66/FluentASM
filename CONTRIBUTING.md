# Contribución

Gracias por interesarte en contribuir a FluentASM. Este proyecto está diseñado para ser accesible, claro y transparente, especialmente si no tienes experiencia previa con compiladores o ensambladores.

## Requisitos previos

Para trabajar en FluentASM necesitas:

| Herramienta | Versión | Para qué |
|---|---|---|
| .NET SDK | 10.0 (o superior) | Compilar y probar el compilador en Phase 1 |
| Git | cualquier reciente | Control de versiones |
| Editor | VS 2022 / VS Code / Rider | Escribir código |
| QEMU | reciente (recomendado) | Ejecutar y probar binarios x64 *bare metal* |
| NASM | 2.16+ | Referencia opcional para verificar bytes x64 |

Siempre usamos la versión más reciente estable de cada herramienta; no se pinchan versiones antiguas.

## Cómo contribuir

1. **Bifurca el repositorio** (haz un *fork*) en GitHub.
2. **Crea una rama nueva** a partir de `develop`, basada en el issue que vas a resolver: `git checkout -b nombre-de-la-rama develop`
3. **Haz tus cambios** y commitea con mensajes claros que expliquen qué hiciste y por qué.
4. **Sube tu rama** al repositorio: `git push origin nombre-de-la-rama`
5. **Abre un Pull Request** para fusionar tu rama en `develop`.

## Primeros pasos en el repositorio

1. Clona tu fork: `git clone https://github.com/<tu-usuario>/FluentASM.git`
2. Entra al directorio: `cd FluentASM`
3. Verifica que compila: `dotnet build src/FluentASM.slnx`
4. Para probar el IDE, despliega o instala su paquete MSIX y abre una carpeta de proyecto con `fluentasm-ide.exe "C:\ruta\miProyecto"`
5. Opcionalmente, instala la entrada de Windows Explorer para carpetas con `.\rsc\FluentASM-MenuContextual.ps1 -i`; usa `-u` para desinstalarla
6. Crea o abre un proyecto de prueba en `src/<nombreProyecto>/` con su archivo `<nombreProyecto>.fproj` (texto legible en Fase 1) y su fuente `sourcesCode.fasm`
7. Ensámblalo con el compilador (`fluentasm`) y pruébalo con el lanzador de pruebas o QEMU
8. Trabaja en una rama propia creada desde `develop`, nunca directamente en `main` ni en `develop`

El IDE y el LSP se validan mediante uso diario, revisión de sus diagnósticos, hover, símbolos y acciones rápidas, y el registro estructurado de sucesos. No crees proyectos `*Tests.csproj` para esta fase.

El repositorio utiliza únicamente dos ramas principales:

| Rama | Propósito |
|---|---|
| `main` | Versión estable del proyecto. Solo recibe código probado y listo para producción. |
| `develop` | Rama de integración. Aquí se fusionan todas las funcionalidades nuevas antes de pasar a `main`. |

Nunca hagas commits directamente en `main` ni en `develop`. Siempre trabaja en una rama propia creada desde `develop`.

## Proceso de trabajo

### Issues (tickets)
Usa los issues para reportar errores, proponer nuevas características o hacer preguntas. Antes de crear uno, busca si ya existe un issue similar para evitar duplicados.

Cada trabajo parte de un issue. La rama de trabajo debe nombrarse haciendo referencia al issue, por ejemplo: `issue-123-mejorar-parser`.

### Pull Requests
Todo cambio debe pasar por un Pull Request dirigido a la rama `develop`.

Al menos una persona del equipo debe revisarlo y aprobarlo antes de fusionarse.

#### Plantilla del PR
Usa la plantilla de `.github/PULL_REQUEST_TEMPLATE.md`. El cuerpo del Pull Request debe declarar las **versiones a publicar**, una línea por proyecto publicable:

```
## Versiones a publicar
ver(core): x.x.x-preview
ver(compiler): x.x.x-preview
ver(lsp): x.x.x-preview
ver(ide): x.x.x-preview
```

Solo se publican los proyectos cuya línea tenga una versión concreta (por ejemplo `ver(core): 0.2.0-preview`). Los que queden con el marcador `x.x.x-preview` no se publican; si no quieres publicar ninguno, deja las cuatro líneas como están. `FluentASM.Sample` no entra en el versionado: no lleva línea de versión ni se publica en releases.

Si cambia una decisión de diseño, incluye o enlaza la sección correspondiente de "Decisiones de diseño" en este documento.

El número declarado en el PR es la fuente de verdad para esa publicación; el detalle está en la sección de versionado.

**Valores sugeridos en cada `push`:** todo `push` de una rama de trabajo debe acompañarse de una propuesta de versiones para el PR, con este formato exacto:

```
Valores sugeridos
ver(core): x.x.x-preview
ver(compiler): x.x.x-preview
ver(lsp): x.x.x-preview
ver(ide): x.x.x-preview
```

La propuesta se calcula con `git tag` y `gh release list` (última versión publicada de cada proyecto) aplicando la regla de "solo se publica una versión estrictamente mayor"; los proyectos sin cambios en la rama conservan el marcador `x.x.x-preview`. Incluye además el motivo breve de cada número (funcionalidad nueva → MINOR, corrección → PATCH, primer release → versión inicial acordada). Así el autor conoce de antemano qué declarar en el PR y el workflow `dev-release.yml` no publica nada por sorpresa.

## Versionado

Cada proyecto publicable se versiona por separado: `core` (`FluentASM.Core`), `compiler` (`FluentASM.Compiler`), `lsp` (`FluentASM.Lsp`) e `ide` (`FluentASM_IDE`). Se sigue el versionado SemVer `MAJOR.MINOR.PATCH`.

| Merge | Versión publicada | Etiquetas | Línea necesaria en el PR |
|---|---|---|---|
| PR → `develop` | `x.x.x-preview` (prerelease) | `core-vx.x.x-preview`, `compiler-vx.x.x-preview`, `lsp-vx.x.x-preview`, `ide-vx.x.x-preview` | `ver(proyecto): x.x.x-preview` con números |
| PR → `main` | `x.x.x` (estable, sin sufijo) | `core-vx.x.x`, `compiler-vx.x.x`, `lsp-vx.x.x`, `ide-vx.x.x` | igual: `ver(proyecto): x.x.x-preview` |

- En los dos flujos el PR se escribe igual (`x.x.x-preview`); al mergear en `main` se publica la misma versión sin el sufijo `-preview`. El PR de promoción `develop` → `main` debe llevar **las mismas líneas `ver(...)`** del ciclo que se está promoviendo.
- Un proyecto no se publica si su línea conserva el marcador `x.x.x-preview` o si no aparece en el PR.
- **Solo se publica una versión estrictamente mayor que la última publicada.** Si la versión del PR es igual o menor, el flujo termina sin publicar y sin fallar (`skip`), dejando constancia en el registro del job.
  - En `develop` la comparación es contra la última *prerelease* del proyecto (`core-v*-preview`, `compiler-v*-preview`, `lsp-v*-preview`, `ide-v*-preview`).
  - En `main` la comparación es contra la última estable (`core-v*`, `compiler-v*`, `lsp-v*`, `ide-v*` sin sufijo).
- Cada publicación adjunta un ZIP `FluentASM.<Proyecto>-v<versión>.zip` con la salida de `dotnet publish -c Release` de ese proyecto.
- `FluentASM.Sample` **queda fuera del versionado**: no recibe versión propia, no genera ZIP ni release. Eso no lo excluye del repositorio: sus cambios se suben al origen (commit y push) como cualquier otro archivo, sin modificar `VERSION` ni las versiones de los proyectos.

**Fuente de verdad del número de versión:** las líneas `ver(...)` del cuerpo del PR en el momento del merge. El flujo escribe esa versión en `<Version>` del `.csproj` **solo en el runner** para publicar; no se commitea nada de vuelta. El archivo `VERSION` (raíz, leído por `src/Directory.Build.props`) es solo el valor por defecto de las compilaciones locales: no decide ninguna publicación.

**Ejemplo de ciclo completo:**

1. PR de `feature/x` → `develop` con `ver(core): 0.2.0-preview` → se publica `core-v0.2.0-preview`.
2. Otro PR a `develop` que vuelve a declarar `ver(core): 0.2.0-preview` → se salta (no es mayor).
3. PR de `develop` → `main` con `ver(core): 0.2.0-preview` → se publica `core-v0.2.0` (estable).
4. PR con `ver(lsp): 0.1.0-preview` y `ver(ide): 1.0.0-preview` → se publican `lsp-v0.1.0-preview` e `ide-v1.0.0-preview`.
5. PR de `develop` → `main` con `ver(lsp): 0.1.0-preview` y `ver(ide): 1.0.0-preview` → se publican `lsp-v0.1.0` e `ide-v1.0.0`.

## Estándares de código

El proyecto sigue convenciones consistentes tanto en el código C# del compilador como en el código `.fasm`:

- **Registros de propósito general:** `gpr` + índice en `camelCase` (`gpr0`–`gpr15`); las unidades de estado `ipr` y `frf` en minúsculas; las magnitudes en minúsculas (`bit`, `byte`, `kiloByte`…); la unidad `Stack` en `PascalCase` y `cpu` en minúsculas; los puertos con nombre del catálogo fijo en minúsculas (`port.com1`, `port.com2`).
- **Verbos, miembros y porciones:** `camelCase` y operador `:` (`copy`, `add`, `flowCall`, `gpr0:32`, `gpr0:8..15`, `numA.value`, `numA.value.length`, `numA.address`, `signos:0.value`, `signos:0..1.value`).
- **Identificadores de usuario (`.fasm`) y variables locales (C#):** `camelCase` (`miCalculadoraCli`, `numA`, `sumar`, `valorOrigen`).
- **Etiquetas locales (`.fasm`):** `@` + `camelCase` (`@bucle`, `@fin`).
- **Comentarios:** `//` hasta fin de línea o `/* ... */` en bloque.
- **No uses abreviaturas crípticas.** `registroDestino` es mejor que `rd`.
- **Fuente única de nombres:** los registros, verbos y reglas del lenguaje se toman siempre de [FLUENT_SYNTAX.md](FLUENT_SYNTAX.md) (común) y [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md) (x64); no se inventan alias.
- `.editorconfig` en la raíz es obligatorio y las advertencias se tratan como errores (`TreatWarningsAsErrors`) en la compilación local y en la publicación.
- En `FluentASM_IDE`, toda nueva llamada P/Invoke debe añadirse en `Helpers/NativeMethods.cs` mediante `[LibraryImport]` (no usar `[DllImport]` dispersos en servicios o controles).

**Verbos y elementos canónicos de Fase 1 (x64 *bare metal*):**

| Categoría | Nombres en FluentASM |
|---|---|
| Transferencia y memoria | `copy`, `exchange`, `conditionalCopy`, `copyBlock`, `fillBlock` |
| Aritmética | `add` (`ADD`/`ADC`), `sub`, `subWithBorrow`, `increment`, `decrement`, `negate`, `multiply`, `divide`, `compare` |
| Lógica y bits | `and`, `or`, `xor`, `not`, `test`, `shiftLeft`, `shiftRightLogical`, `rotateLeft`, `rotateRight`, `testBit`, `setBit`, `clearBit`, `toggleBit` |
| Banderas (`frf`) | `carry`, `direction`, `interrupt`, condiciones (`zero`, `carry`, `overflow`, `parity`, y alias legibles `equal`, `notEqual`, `below`, `belowOrEqual`, `above`, `aboveOrEqual`) |
| Pila (`Stack`) | `Stack.push`, `pop(Stack)`, `Stack.reserve`, `Stack.release` |
| Control de flujo (`ipr`) | `flowJump`, `flowCall`, `flowStackJump`, `flowLoop` |
| Hardware (*bare metal*) | `cpu.noOperation`, `cpu.pause`, `cpu.halt`, `port.com1`, `port.com2` |

**Nombres prohibidos (legacy o descartados):** `Ipr`/`Frf` (usar `ipr`/`frf`), `Gpr0`–`Gpr15` (usar `gpr0`–`gpr15`), `Rax`, `Eax`, `Rcx`–`R15`, `RIP`, `rFlags`/`RFLAGS`, `.low32`/`.low16`/`.low8`/`.high8` (usar `:32`, `:16`, `:8`, `:8..15`), nombres e instrucciones con signo (`IMUL`, `IDIV`, `CQO`, `MOVSX`/`MOVSXD`, `SAR`, `JL`/`JGE`/`JLE`/`JG`, `JS`/`JNS`, condiciones `frf.sign`/`frf.less`/`frf.lessOrEqual`/`frf.greater`/`frf.greaterOrEqual`) y verbos descartados (`copyUnsigned`, `multiplyWide`, `divideSigned`, `signExtend`), `loadAddress` (usar `gprN.copy(símbolo.address)`), la sintaxis de corchetes `[...]`/`Port[...]` (usar `.value`/`.address`/posición o `port.comN`), `Mov`, `Alu`/`.alu`, `subNoWrite`, `andNoWrite`, `gprN.test(...)`, `gprN.compare(...)`, `gprN.add(...)`, `gprN.addWithCarry(...)`, `Gpr.mult<2,0>`, `Push`, `Pop`, `stackWrite`, `stackRead`, `Jmp`, `Je`–`Jnp`, `Call`, `Ret`, `Nop`, `Hlt`, `Movzx`, `Movsx`, `Lea`.

## Estructura del código fuente (`src/`)

**No existen proyectos de pruebas formales (`*Tests.csproj`) ni generación de tests automáticos.**
La validación del compilador se realiza compilando y ejecutando directamente ejemplos reales en `FluentASM.Sample` (y/o en QEMU *bare metal*). `FluentASM.Sample` varía libremente con cada función: no entra en el versionado ni se publica como release, pero sus cambios se suben al origen sin modificar las versiones.

```
src/
  FluentASM.Core/           → Lexer, parser, validador Tipo 1 / ATM, codificador x64, emisor de imagen plana y LanguageCatalog de solo lectura
  FluentASM.Compiler/       → CLI (fluentasm): lee .fproj y sourcesCode.fasm y genera la salida .x64
  FluentASM.Build/          → Biblioteca interna (net10.0) con el motor de compilación compartido por FluentASM.Compiler y FluentASM_IDE (Fase 2A); sin release propia
  FluentASM.Lsp/            → Servicio de lenguaje en proceso (ILanguageService): diagnósticos, resaltado, completado, hover, símbolos y acciones rápidas; Docs/ aloja fasm.<lang>.fdoc.json y FdocCatalog; no depende de WinUI
  FluentASM_IDE.Common/     → Utilidades compartidas de la capa IDE (normalización de texto)
  FluentASM_IDE/            → Banco de trabajo WinUI 3: abre y edita la fuente de un proyecto y ofrece asistencia del lenguaje
  FluentASM.Sample/         → Validación manual (no se versiona ni se publica; sí se sube al origen)
  miCalculadoraCli/         → Programa de ejemplo mínimo de Fase 1 (.fproj + sourcesCode.fasm)
  fSample/                  → Proyecto único de validación manual de F2B: salida por COM1 y arranque en QEMU con F5 / /run
```

La arquitectura sigue la dirección `FluentASM.Core` → `FluentASM.Lsp` → `FluentASM_IDE`: la UI consume `ILanguageService` y no mantiene catálogos del lenguaje ni expresiones regulares propias. `FluentASM.Lsp` y `FluentASM_IDE` participan en los flujos de publicación de releases generando ZIPs `FluentASM.Lsp-v<versión>.zip` y `FluentASM.IDE-v<versión>.zip`.

```
rsc/
  FluentASM-MenuContextual.ps1          → Instalador temporal del menú de Windows Explorer para carpetas (HKCU)
  stitch_fluentasm_minimalist_ide/      → Referencias visuales del IDE (maquetas HTML y capturas)
```

El script se usa con `-i` para instalar y con `-u` para desinstalar; `-path` permite indicar explícitamente otro ejecutable. Escribe únicamente en `HKCU\Software\Classes`, por lo que no requiere permisos de administrador. Es un puente temporal hasta evaluar una extensión COM `IExplorerCommand` en C# NativeAOT.

La solución .NET de Fase 1 es `src/FluentASM.slnx`. Las compilaciones locales toman la versión de `VERSION` (raíz) mediante `src/Directory.Build.props`; las releases usan la versión declarada en el PR (ver «Versionado»).

Las carpetas `Proposal00/` y `Proposal01/` en la raíz se conservan únicamente como archivo histórico de diseño.


## Visión del proyecto

### Qué es FluentASM

FluentASM es un lenguaje ensamblador moderno, práctico, seguro, eficiente y cómodo. Combina una estructura **fluida guiada por contexto (*type-state*)** con **bloques `{}` legibles**, midiendo toda información físicamente en **`bit:N`** y **`byte:N`** y traduciendo directamente a **código máquina nativo** sin máquina virtual ni *runtime*.

### Principios rectores

1. **Claridad y honestidad física.** Prefiere `gpr0.copy(gpr1)` sobre `mov rax, rcx`. Todo constructo refleja lo que ocurre físicamente en la CPU.
2. **Estructura *type-state* + bloques legibles.** La cabecera del programa sigue un flujo guiado por el nombre del proyecto (`Proyecto.data(...).execute(...).initialize()`), con un argumento por método fluido (comas solo en listas homogéneas). Adentro, bloques `{}` claros: sin `()` señala estado/porción (`gpr0:32`, `frf.zero`), con `()` ejecuta una instrucción real (`gpr0.copy(...)`).
3. **Un solo modelo físico (`bit` / `byte`).** Sin abstracciones como `int`, `float`, `string` o `struct`.
4. **Principio de Garantía de Completitud y cero datos duros en ejecución.** Las plantillas aportan valores predeterminados explícitos. Dentro de `.execute(...)` no se escriben datos literales mágicos: el estado base limpio se expresa con `defaultValue`, y los valores reales viven en `.data(...)` o recursos externos.
5. **Seguridad Tipo 1 y eficiencia.** Cero código oculto en tiempo de ejecución. El compilador valida tamaños, porciones, banderas válidas y contratos de llamada antes de emitir bytes.
6. **Libertad *bare metal* y evolución multi-CPU.** Se diseña libre de ataduras a sistemas operativos existentes, implementando primero x64 real y extrayendo el estándar multi-arquitectura al sumar una segunda CPU.

### Qué FluentASM NO es

- No es un lenguaje de alto nivel con recolección de basura ni tipos abstractos.
- No es un compilador optimizador que reordene o invente código oculto a espaldas del programador.
- No es una máquina virtual ni requiere *runtime* instalado.

**Principio fundamental:** nada en FluentASM es una "caja negra". Todo se reduce a instrucciones y bytes visibles.


## Modelo de ejecución y convenciones (Fase 1)

### Objetivo de Fase 1: x64 *Bare Metal*

- **Salida:** imagen plana (`.x64`, bytes puros sin cabecera PE/ELF), independiente de posición (PIC), ejecutable en arrancador en memoria o emulador QEMU.
- **Sin OS previo:** el lenguaje no impone convenciones de Windows ni Linux como obligatorias en el diseño, aunque adopta un mapeo físico determinista y claro para rutinas.

### Layout de la imagen plana (Fase 1)

- **La CPU arranca en el offset 0:** la rutina de entrada (`entryPoint`, `main` por convención) se emite primero. Las demás rutinas conservan el orden de declaración. No se inserta un salto inicial.
- **Secciones contiguas:** `.execute` ocupa `[0, ExecuteSize)` y `.data` empieza exactamente en `ExecuteSize`. No hay alineación fija a 16 bytes ni relleno `0x90` entre secciones.
- **Datos empaquetados:** los símbolos de `.data` se escriben en orden de declaración y sin relleno individual. Una alineación por dato solo se añadirá si una necesidad de rendimiento demostrada lo justifica y con una decisión propia.
- **Imagen = instrucciones + datos:** el `.x64` no contiene cabecera, tabla de secciones, índice, símbolos ni mapa. La CPU no necesita metadatos para ejecutarlo.
- **Mapa externo exacto:** `ImageMap` / `--map` describe la imagen para auditoría. Su tamaño total coincide con el fichero y la suma de sus secciones es exactamente `ImageSize`; la entrada aparece en el offset 0.

### Convención de registros y llamadas en Fase 1

| Concepto | Registro físico asignado |
|---|---|
| Entrada 1 | `gpr1` |
| Entrada 2 | `gpr2` |
| Entrada 3 | `gpr8` |
| Entrada 4 | `gpr9` |
| Retorno principal | `gpr0` |
| Puntero de pila | `gpr4` (`Stack`) |
| Puntero de marco | `gpr5` |

### Contratos de llamada y pila

- Las llamadas se escriben con contrato visible: `ipr.flowCall(c -> c.target(rutina).inputs(...).output(...))` (o `ipr.flowCall(rutina)` si no tiene entradas ni salida).
- Al salir de `flowCall`, el compilador **invalida lógicamente** los registros usados como entrada para evitar lecturas accidentales (sin emitir instrucciones ocultas).
- Toda rutina declara su retorno (`d.returns(...)`), recibe alias tipados en `d.run(...)` si tiene entradas, y cierra explícitamente con `ipr.flowStackJump()` o `cpu.halt()`.
- La pila crece hacia abajo y debe estar alineada a 16 bytes al ejecutar `ipr.flowCall(...)`.


## Pipeline del compilador y Diagnósticos (Fase 1)

### Etapas del proceso

```
.fproj + sourcesCode.fasm → Léxico/Sintáctico → Validador Tipo 1 y ATM → Selección de verbos → Layout → Codificador x64 → Imagen .x64
```

| Etapa | Invariante al terminar |
|---|---|
| Léxico y Sintáctico | Árbol sintáctico válido siguiendo el flujo *type-state* y bloques |
| Validador Tipo 1 / ATM | Sin datos duros en `.execute`, anchos `bit`/`byte` consistentes, contratos `flowCall` y banderas `frf` verificados |
| Layout | Cada rutina y símbolo tiene `Offset`; saltos `rel8`/`rel32` convergidos de forma determinista |
| Codificación y Emisión | Codificación más corta determinista; todas las relocalizaciones resueltas |

### Rangos de diagnóstico (v1)

| Rango | Etapa |
|---|---|
| `FASM1xxx` | Léxico y sintáctico |
| `FASM2xxx` | Programa, símbolos, secciones y datos duros en `.execute` |
| `FASM3xxx` | ATM (`bit`/`byte`), registros, porciones y banderas |
| `FASM4xxx` | Operandos, direccionamiento, verbos y flujo |
| `FASM5xxx` | Contratos de llamada (`flowCall`), pila y alineación |
| `FASM9xxx` | Errores internos del compilador |


## Archivos de proyecto y evolución del ecosistema

### Fase 1 (Texto simple legible)

Cada proyecto vive en su carpeta `src/<nombreProyecto>/` y contiene:
- `<nombreProyecto>.fproj`: archivo de configuración en **texto simple legible** (nombre del proyecto, arquitectura `x64`, archivos fuente, punto de entrada).
- `sourcesCode.fasm`: código fuente cuyo identificador raíz coincide con el nombre definido en el `.fproj`.

Cuando hay múltiples proyectos en una solución, se agrupan mediante un `.fworkspace` también en texto simple en Fase 1.

En Fase 2C el `.fproj` distingue su papel dentro de una publicación mediante `kind = application | part` (por defecto `application`). El `.fworkspace` declara una aplicación y sus partes internas; solo la aplicación genera un artefacto público. Las partes se editan y se diagnostican, pero su código se integra en la aplicación y no se publican como binarios autónomos.

### Fases posteriores (Ecosistema completo)

Una vez que el compilador de Fase 1 genere y ejecute binarios reales, se incorporarán de forma incremental:
- Formatos binarios indexados para `.fproj` y `.fworkspace` junto con el CLI `fasm_admin`.
- Contenedores `.bin` ("Partes") como material componible (fuente/IR, contratos, dependencias y exports/imports), no como imágenes `.x64` renombradas.
- Catálogo multilingüe `fasm.fdoc` para documentación de símbolos.
- Integración del entorno `FluentASM_IDE`, ya activo como banco de trabajo, con formatos binarios, espacios de trabajo y herramientas del ecosistema.


### Multi-arquitectura y Partes `.bin` (visión)

- **Una sintaxis, varios targets:** `FLUENT_SYNTAX.md` define el núcleo portable; cada arquitectura tiene su documento (hoy `FLUENT_SYNTAX_X64.md`). No se bifurca el lenguaje por CPU: se describe qué registros, codificaciones, banderas, alineaciones y convenciones tiene cada target.
- **Intrínsecos explícitos:** una instrucción o recurso exclusivo de una arquitectura se expone como intrínseco documentado y diagnosticable. Si el target no lo soporta, el compilador lo rechaza; nunca genera una traducción silenciosa que cambie el resultado.
- **Mismo resultado observable:** un programa escrito solo con el núcleo común debe producir el mismo resultado en todas las arquitecturas soportadas, aunque sus bytes y registros físicos difieran.
- **Imagen plana por target:** cada arquitectura produce su `.x64` (o el equivalente de su ISA) con instrucciones y datos, sin cabecera ni índice. El mapa sigue siendo auditoría externa.
- **Partes `.bin` componibles:** una Parte es material para volver a componer y optimizar (fuente/IR con contratos, dependencias y exports/imports), no una imagen final renombrada. Su diseño pertenece a la Fase 4 y exige un consumidor real (enlazador, cargador o herramienta).

## Roadmap

| Fase | Objetivo |
|---|---|
| **1 (Actual)** | Compilador en .NET (`.fproj` simple, léxico, parser, validador Tipo 1, codificador x64 mínimo viable) + imagen plana `.x64` ejecutada en lanzador de pruebas / QEMU *bare metal*, con banco de trabajo local LSP/IDE |
| **2** | Ampliación de x64 (memoria avanzada, bloques, utilidades de arranque en QEMU), publicación multi-proyecto y auditoría de imagen por CLI. Las Partes `.bin` no pertenecen a esta fase. |
| **3** | LSP estándar (JSON-RPC 2.0 por stdio) y segunda arquitectura real (ARM64 / RISC-V en QEMU), con núcleo común y descriptor por target extraído de implementaciones reales |
| **4** | Formatos binarios del ecosistema (`.fproj`, `.fworkspace`, `fasm_admin`, `fasm.fdoc`), Partes `.bin` componibles, herramientas escritas en FluentASM y extensiones x64 avanzadas (SIMD, x87, sistema/paginación) |
| **5** | Ejecutables de sistemas operativos (PE/ELF) si se requieren; el IDE `FluentASM_IDE`, activo desde Fase 1 como banco de trabajo, se completa según su propia hoja de ruta |
| **6** | Auto-albergue (*self-hosting*) y operación independiente sin OS previo |


## Vocabulario prescriptivo

### Reglas de diseño

1. **Un concepto, un nombre.** Los sinónimos antiguos se rechazan como legacy.
2. **Definir por lo que hace físicamente.** Entradas, salidas y efecto observable.
3. **Anchos siempre explícitos.** `bit:N` o `byte:N`; nunca "palabra" ni "entero" a secas.
4. **Sin `()` = parte o estado; con `()` = acción ejecutada.**


## Decisiones de diseño

Una decisión que afecte a más de un archivo (formato, sintaxis, arquitectura de código, compatibilidad) se registra aquí en `CONTRIBUTING.md`. Las decisiones no se editan: si una cambia, se escribe una nueva que la reemplaza.

Para debates internos, usa documentos locales con prefijos `proposal-`, `idea-` o `plan-`. Estos **no se suben al origen**.


### Decisión 0007 — Pacto de Diseño v1: *Type-State* fluido, `bit`/`byte`, Seguridad Tipo 1 y x64 *Bare Metal* (2026-11-17)

*(Reemplaza la Decisión 0006 y resuelve las contradicciones entre `Proposal00` y `Proposal01`).*

**Contexto:** Las especificaciones iniciales (`Proposal00`) y la propuesta extendida (`Proposal01`) presentaban tensiones entre ergonomía, reglas extremas sin datos literales, sintaxis incompatibles (`.alu` vs `destino.verbo`, `program ... end` vs constructor fluido con nombre de proyecto) y un alcance inicial inabarcable (`.fproj` binario, `fasm.fdoc`, SIMD/VMX/IDE desde Fase 1).

**Decisión:**
1. **Estructura:** Raíz igual al nombre del proyecto (`.fproj`), flujo *type-state* (`Proyecto.data(...).execute(...).initialize()`) con bloques `{}` y un argumento por método fluido (comas solo en listas homogéneas).
2. **Modelo de datos:** Solo `bit:N` y `byte:N` (+ múltiplos). Sin datos duros en `.execute(...)`; se usa `defaultValue` para el estado limpio en código y `.data(...)` (`.value(...)` o recursos) para valores concretos.
3. **Contratos y llamadas:** Verbo unificado `destino.verbo(fuente)` y llamadas visibles `ipr.flowCall(c -> c.target(...).inputs(...).output(...))` con invalidación lógica de entradas al retornar.
4. **Alcance Fase 1:** x64 *bare metal* (incluyendo `cpu.halt()`, `frf.interrupt()` y `Port[...]`), `.fproj`/`.fworkspace` en texto simple legible, diferiendo binarios de producto, `fasm_admin`, `fasm.fdoc`, IDE, SIMD/x87 y multi-CPU a fases posteriores.

**Consecuencias:**
- **Ganancia:** Lenguaje coherente, predecible, seguro en tiempo de compilación (Tipo 1), alineado con el flujo creativo *type-state* y viable para implementar en .NET desde el día uno.
- **Pérdida:** Rompe compatibilidad con sintaxis de borradores previos (`.alu`, `.copy(... to ...)`, `program ... end`, `Rax`).
- **Mitigación:** `Proposal00/` y `Proposal01/` quedan como archivo histórico; los 4 documentos oficiales de raíz se alinean bajo esta única especificación.


### Decisión 0008 — Formato `.fproj` v1 en texto simple legible (2026-11-17)

**Contexto:** El Pacto v1 exige `.fproj` en texto simple legible para Fase 1, pero no fija su gramática. Sin un formato único, el CLI, el ejemplo `miCalculadoraCli` y las pruebas no podrían validarse de extremo a extremo.

**Decisión:**
1. **Texto UTF-8** con una asignación `clave = valor` por línea. Se admiten líneas en blanco, comentarios `//` hasta fin de línea y valores entre comillas dobles cuando contienen espacios. Las claves son sensibles a mayúsculas y minúsculas.
2. **Claves canónicas:** `name` (obligatoria), `architecture` (por defecto `x64`), `entryPoint` (por defecto `main`), `source` (obligatoria y repetible, una por archivo fuente) y `output` (por defecto `<name>.x64`, solo nombre de archivo).
3. **Identidad:** `name` es un identificador de usuario `camelCase` y debe coincidir exactamente con el nombre del archivo `<name>.fproj`.
4. **Diagnósticos:** la lectura del `.fproj` se reporta con el rango `FASM2xxx` (`FASM2001` archivo ausente o ilegible, `FASM2002` sintaxis o clave desconocida, `FASM2003` campo obligatorio ausente, `FASM2004` campo o fuente duplicada, `FASM2005` arquitectura no soportada, `FASM2006` identificador inválido, `FASM2008` fuente inexistente, `FASM2009` nombre distinto al archivo).
5. **Diferido:** los formatos binarios indexados, `.fworkspace` y `fasm_admin` siguen reservados para fases posteriores.

**Consecuencias:**
- **Ganancia:** El proyecto es legible, diffeable y parseable sin dependencias externas; los valores predeterminados quedan documentados bajo el Principio de Garantía de Completitud.
- **Pérdida:** No se admiten comentarios de bloque ni estructuras anidadas en `.fproj` v1.
- **Mitigación:** Si el formato crece, se escribirá una decisión nueva que reemplace esta.


### Decisión 0009 — Activación temprana de `FluentASM.Lsp` / `FluentASM_IDE` y exposición de `LanguageCatalog` en `Core` (2026-11-20)

*(Actualiza el diferimiento del IDE previsto en la Decisión 0007 sin alterar sus demás pilares).*

**Contexto:** Para crear aplicaciones reales de prueba y extender la sintaxis de Fase 1 con agilidad, se requiere un entorno de edición conectado directamente a la verdad del compilador. Mantener catálogos duplicados en `FluentASM.Lsp` y `FluentASM_IDE` provocó desincronización con la sintaxis v1.

**Decisión:**
1. **Banco de trabajo temprano:** `FluentASM.Lsp` y `FluentASM_IDE` pasan a desarrollarse activamente desde Fase 1 como entorno de prueba y evolución del lenguaje (en modo proyecto único e integración *in-process*).
2. **Fuente única en `Core`:** `FluentASM.Core` expone el catálogo público de solo lectura `LanguageCatalog`, proyectado desde `RegisterModel`, `VerbCatalog`, `FlagCatalog` y `DiagnosticIds`, consumido exclusivamente por `FluentASM.Lsp` (nunca duplicado en la UI).
3. **Validación y publicaciones:** La validación del IDE/LSP se apoya en el uso diario + registro estructurado de sucesos de fallos (sin proyectos `*Tests.csproj`). La incorporación del LSP/IDE a los flujos automáticos de release se aborda al cerrar su hito inicial.

**Consecuencias:**
- **Ganancia:** Cualquier extensión de sintaxis en `Core` se refleja automáticamente en resaltado, diagnósticos y completado del IDE; se elimina la duplicación de tablas.
- **Pérdida:** Aumenta ligeramente la superficie pública de solo lectura de `FluentASM.Core`.
- **Mitigación:** `LanguageCatalog` es estrictamente de solo lectura y no altera el pipeline público existente (`Lexer`, `Parser`, `SemanticAnalyzer`, `X64ImageBuilder`).


### Decisión 0010 — Modelo de proyecto único e integración Windows del IDE de Fase 1 (2026-11-20)

**Contexto:** La validación del IDE necesita abrir proyectos reales sin anticipar todavía los formatos binarios del ecosistema ni introducir una extensión COM que complique el despliegue. También requiere que la aplicación empaquetada abra archivos y carpetas mediante mecanismos nativos de Windows.

**Decisión:**
1. **Arquitectura en capas:** `FluentASM.Core` conserva la verdad del lenguaje y expone `LanguageCatalog` en modo de solo lectura; `FluentASM.Lsp` implementa `ILanguageService` *in-process*, sin WinUI ni `Windows.Storage`; `FluentASM_IDE` consume ese servicio y `FluentASM_IDE.Common` aporta utilidades compartidas sin semántica del lenguaje. La UI no replica catálogos ni expresiones regulares: completado, hover, símbolos y acciones rápidas proceden de `ILanguageService`.
2. **Modelo de proyecto único:** en Fase 1, cada carpeta representa un proyecto. El `.fproj` se abre en modo de solo lectura y `sourcesCode.fasm` es la fuente editable. Se difieren la edición de `.fproj`, la gestión de `.fworkspace` y cualquier integración con Git.
3. **Asociación y ejecución de archivos:** el manifiesto usa `<uap:Extension Category="windows.fileTypeAssociation">` con `<uap:FileTypeAssociation>` para `.fproj` y `.fasm`, y `<uap5:Extension Category="windows.appExecutionAlias">` para exponer `fluentasm-ide.exe`. El alias queda disponible después de desplegar o instalar el MSIX.
4. **Integración temporal con Explorer:** `rsc/FluentASM-MenuContextual.ps1` registra `Directory\shell\FluentASM` y `Directory\Background\shell\FluentASM` en `HKCU`, sin permisos de administrador; usa el alias por defecto y conserva `-path` como sustitución explícita. No se introduce una DLL COM: la extensión `IExplorerCommand` en C# NativeAOT se evaluará en una fase posterior.

**Consecuencias:**
- **Ganancia:** La aplicación empaquetada abre proyectos y fuentes con integración de Windows, mientras la IDE puede validarse de inmediato sobre un único directorio de proyecto.
- **Pérdida:** El menú de Explorer es una entrada clásica de Windows 11 y el alias requiere una instalación o despliegue previo; no hay todavía un modelo de espacios de trabajo ni integración con Git.
- **Mitigación:** El registro temporal es reversible con `-u` y no modifica el sistema más allá de `HKCU`; las capacidades ampliadas se incorporarán mediante decisiones posteriores.

### Decisión 0011 — Geometría de ventana (`WorkArea` + DWM), centralización `[LibraryImport]` y legibilidad base del IDE (2026-11-23)

* **Contexto:** Al incorporar el arranque centrado multi-monitor en `FluentASM_IDE` (Fase 1C), las ventanas estándar de Windows presentan marcos invisibles asimétricos (izquierda, derecha y abajo, pero no arriba) que rompían la simetría visual del margen, además de requerir llamadas Win32/DWM reutilizables a medida que crezca el IDE.
* **Decisión:**
  1. **Centralización de interoperabilidad nativa:** Todas las llamadas no administradas de `FluentASM_IDE` (`user32.dll`, `shcore.dll`, `dwmapi.dll` y futuras APIs Win32) deben vivir centralizadas en `FluentASM_IDE/Helpers/NativeMethods.cs` usando `[LibraryImport]` (`internal static partial class`) en lugar de `[DllImport]` dispersos por servicios o vistas.
  2. **Posicionamiento visual simétrico sobre `WorkArea`:** `Services/WindowGeometryService.cs` calcula el arranque centrado sobre `WorkArea` en el monitor activo del cursor con un hueco pequeño (`EdgeGapRatio = 0.008`, `10–18 DIP`), compensando los bordes invisibles DWM (`GetSystemMetricsForDpi` + `DWMWA_EXTENDED_FRAME_BOUNDS`) y leyendo métricas reales de sistema/presentador sin constantes visuales fijas.
  3. **Respeto a *Windows Snap* y persistencia mínima diferida:** Si el usuario mueve, redimensiona o acopla la ventana con *Snap*, el servicio no la recentra mientras sus límites visibles quepan en `WorkArea`. En `LocalFolder/window-state.json` (estado efímero de aplicación, ajeno al workspace) solo se persiste `IsMaximized`; recordar dimensiones elegidas por el usuario queda diferido hasta definir el almacenamiento de ajustes del editor.
  4. **Tipografía base del editor:** `RichEditBox` y la columna de números de línea (`LineNumbersText`) usan `FontSize="16"` sincronizado en `MainPage.xaml`.

### Decisión 0012 — Arquitectura MVVM modular, DI, mensajería tipada, Settings de aplicación y tema unificado en `FluentASM_IDE` (2026-11-27)

* **Contexto:** Tras completar la base funcional del editor de proyecto único (Fases 1A–1E), `MainPage.xaml.cs` seguía concentrando la fontanería del editor (`RichEditBox`, resaltado, `ICodeEditor`, `IntelliSenseOverlay`) y servicios UI directos, dificultando la incorporación ordenada de los paneles de Fase 2.
* **Decisión:**
  1. **Contenedor DI y ViewModels por componente:** `App.xaml.cs` configura `Microsoft.Extensions.DependencyInjection` (`IServiceProvider`, con versión fijada explícitamente en `FluentASM_IDE.csproj`). `MainPageViewModel` coordina el *shell* y expone los ViewModels hijos (`EditorViewModel`, `StatusDockViewModel`, `CommandPaletteViewModel`) enlazados mediante `{x:Bind}` desde `MainPage.xaml`, evitando *Service Locator* dentro de los `UserControl`.
  2. **Mensajería desacoplada:** `CommunityToolkit.Mvvm` (`[ObservableProperty]`, `[RelayCommand]`) gobierna cada par Vista ↔ ViewModel; `WeakReferenceMessenger` se reserva exclusivamente para mensajes tipados (`record`) entre componentes independientes, asegurando despacho a `DispatcherQueue` cuando procedan de hilos secundarios.
  3. **Servicios UI y preferencias de aplicación:** Los diálogos modales y selección de carpetas se abstraen tras `IDialogService` e `IFolderPickerService` (delegando en el selector nativo Win32 de `Helpers/NativeMethods.cs`). `ISettingsService` persiste únicamente `LastOpenedFolder` mediante `Microsoft.Windows.Storage.ApplicationData` (`GetDefault()` en MSIX y `GetForUnpackaged(...)` en *unpackaged*, alineado con `Package.appxmanifest`), sin reabrir proyectos automáticamente al iniciar y manteniendo `window-state.json` separado bajo la `Decisión 0011`.
  4. **Encapsulación del Editor:** `Controls/CodeEditorControl` encapsula `RichEditBox`, numeración de líneas, fachada `ICodeEditor`, `EditorUndoHistory`, `AutoPairAssist` e `IntelliSenseOverlay`, sin enlazar el texto completo mediante `TwoWay` string binding en XAML.
  5. **Tema temporal unificado:** `App.xaml` conserva ambos `ThemeDictionaries` (`Light` y `Dark`) apuntando a los valores claros y fija `RequestedTheme="Light"` mientras no se diseñe la paleta oscura, evitando inconsistencias con controles nativos del sistema.

### Decisión 0013 — Motor interno `FluentASM.Build`, experiencia de compilación F2A y fronteras de Fase 2 (2026-11-30)

* **Contexto:** El issue #45 necesita que el CLI y el IDE ejecuten exactamente el mismo pipeline de compilación sin modificar `FluentASM.Core`, y que el IDE presente estados y diagnósticos de forma persistente, legible y sin ocupar código con paneles permanentes. También es necesario separar explícitamente el trabajo de compilación F2A de la ejecución QEMU y del modelo multi-proyecto.
* **Decisión:**
  1. **Biblioteca interna compartida:** `src/FluentASM.Build/` (`net10.0`, sin WinUI) contiene `ProjectCompiler` y `CompileResult` públicos y es consumida por `FluentASM.Compiler` y `FluentASM_IDE`. Al igual que `FluentASM_IDE.Common`, es una dependencia interna: no tiene línea `ver(build)`, ZIP ni release propios en los workflows, y se empaqueta dentro de los productos que la referencian. `FluentASM.Core` no se modifica.
  2. **Reserva de `FluentASM.Projects`:** el modelo independiente de proyectos y espacios de trabajo se reserva para una futura biblioteca `FluentASM.Projects` en Fase 2C. No se crea ni se incorpora a F2A.
  3. **Estado persistente y diagnósticos sin panel permanente:** `StatusDock` reserva posiciones fijas para `Edition`, `Compilation` y `Execute`; los contadores de `Errores` y `Advertencias` solo son visibles cuando su valor es mayor que `0`. No se usan píldoras ni avisos efímeros ni se añade un panel inferior fijo de problemas.
  4. **Gutter y navegación causal:** se eliminan los números de línea. Un carril estrecho de ancho estable, con filas e iconos proporcionales a la fuente y a la altura de línea, muestra únicamente el diagnóstico de mayor prioridad (`Error > Warning`). Un buscador flotante ordena los diagnósticos por fase causal (`FASM1xxx` → `FASM2xxx` → `FASM3xxx` → `FASM4xxx` → `FASM5xxx`, después severidad y posición) y desplaza el editor para mantener la línea seleccionada en la zona no cubierta por el buscador.
  5. **Iconografía compatible con MIT:** se usan exclusivamente `Fluent UI System Icons` y `Segoe Fluent Icons`. `Visual Studio Image Library` queda descartada por sus condiciones de licencia.
  6. **Fronteras de comandos:** `/disasm` se descarta por ahora. `FormatOnBuild` queda activado por defecto. En Fase 2B, `F5` (`/run`) ejecutará mediante QEMU en una ventana externa con puertos; en Fase 2C se incorporará el modo multi-proyecto con `Ctrl+Tab` y `Ctrl+Shift+Tab`, sin funciones de equipos.
* **Consecuencias:** El IDE compila el mismo `.x64` que el CLI sin duplicar el pipeline; los diagnósticos permanecen accesibles sin alterar la distribución del editor; y los formatos de workspace, la ejecución y la colaboración no se anticipan dentro de F2A.

### Decisión 0014 — Iconografía MIT empaquetada, gutter de diagnósticos y zonas de estado del dock (2026-11-30)

* **Contexto:** La `Decisión 0013` fija la dirección (iconografía MIT, `StatusDock` por estados y gutter sin números de línea), pero el Paso 2 de #45 necesita una implementación concreta y auditable: una fuente de iconos con licencia verificable, un catálogo de glifos que no pueda derivar, métricas de gutter que no se dupliquen y un dock cuyas zonas no se reordenen al cambiar de estado.
* **Decisión:**
  1. **Fuente MIT fijada por commit:** se empaqueta `Assets/Fonts/FluentSystemIcons-Regular.ttf` y `Assets/Fonts/FluentSystemIcons-LICENSE.txt` de `microsoft/fluentui-system-icons`, commit `a3de63245b4fa49c30e20d9838593a105affe774` (MIT, familia interna `FluentSystemIcons-Regular`). El manifiesto oficial del mismo commit se conserva reducido a los iconos realmente usados en `Assets/Fonts/FluentSystemIcons-Regular.used.json`; no se distribuyen los `.woff`, `.woff2` ni el CSS.
  2. **Catálogo central y verificación automática:** `Models/FluentIcon.cs` es la única fuente de verdad de los glifos: ningún control ni ViewModel escribe un punto de código suelto. `Assets/Fonts/verify-fluent-icons.ps1` contrasta cada constante y cada glifo literal del XAML contra el manifiesto oficial y contra la tabla `cmap` de la fuente incluida, y rechaza cualquier escape `\uXXXX` fuera del catálogo. `pwsh -File src/FluentASM_IDE/Assets/Fonts/verify-fluent-icons.ps1` es parte de la validación local; `-RefreshOfficial` vuelve a descargar el JSON oficial del commit fijado.
  3. **Inclusión en MSIX y en *unpackaged*:** la fuente y su licencia se declaran como `Content` con `CopyToOutputDirectory` y `CopyToPublishDirectory` en `FluentASM_IDE.csproj`. `App.xaml` declara la familia `FluentIconFontFamily` con la gramática `ms-appx:///…ttf#FluentSystemIcons-Regular, Segoe Fluent Icons` (familia empaquetada y familia de respaldo del sistema). `Services/FluentIconFont` detecta la identidad de paquete y, en las publicaciones `WindowsPackageType=None`, sustituye el recurso por la URI `file://` real del archivo junto al ejecutable antes de que se cargue el XAML. «Segoe Fluent Icons» queda como familia de respaldo.
  4. **Variante oficial única:** todos los iconos usan la variante `20_regular` porque se dibujan entre 13 y 16 DIP; las variantes de 24 px están pensadas para tamaños mayores y las de 16 px para pictogramas de 12 DIP o menos.
  5. **Métrica única del editor:** `CodeEditorControl` deriva la geometría de `EditorBox.FontSize` (`LineHeight = fuente × 1.375`, `ancho del gutter = ⌈altura × 1.05⌉`, `icono = redondeo(fuente × 0.875)`) y la aplica al interlineado del `RichEditBox`, al ancho del carril, al tamaño de sus iconos y al cálculo del overlay de sugerencias. La constante duplicada `EditorLineHeight = 22.0` y el `LineHeight="22"` del XAML desaparecen.
  6. **Gutter de diagnósticos:** un carril sin texto y sin números de línea: solo las líneas con error o advertencia muestran un `FontIcon`, con prioridad `Error > Warning`. Los diagnósticos sin ubicación o de otro archivo no se asocian a ninguna línea. El carril es ligero: no crea una fila por línea del documento, sino una por línea **con incidencias**; cada fila reserva, mediante su altura de bloque, el espacio hasta la siguiente línea con incidencias, de modo que el alto total del carril coincide con el del documento y el scroll sigue sincronizado. La rueda del ratón sobre el carril desplaza el editor, no el carril. Al pulsar una fila se selecciona el rango del diagnóstico y `DiagnosticAdorner` abre la tarjeta de detalle con sus correcciones rápidas; la tarjeta queda fijada y no exige que el puntero permanezca sobre el icono. `EditorViewModel.LineNumbersText` se retira.
  7. **Posición del gutter medida, no calculada:** la altura vertical de cada icono no se deduce de `relleno + (línea − 1) × altura de línea`, sino que se **mide** sobre el `RichEditBox` con `ITextRange.GetRect(PointOptions.ClientCoordinates | IncludeInset | AllowOffClient)` sobre el rango del propio diagnóstico (acotado a su línea), como ya hacía el overlay de sugerencias con el caret. La posición medida es la del texto en la vista; sumando el desplazamiento que el carril comparte con el editor se obtiene la posición en el contenido, que es donde vive el carril. Así el icono queda exactamente a la altura del texto marcado aunque cambien el relleno, el interlineado o la tipografía, y el carril vuelve a medirse cuando el editor cambia de tamaño. La geometría calculada a partir de la métrica solo se usa como respaldo mientras el control todavía no puede medir. En el mismo sentido, las coordenadas de cliente que devuelve `GetRect` ya son las de la vista: `DiagnosticAdorner` no resta el desplazamiento otra vez al anclar la tarjeta ni al resolver el diagnóstico bajo el puntero.
  8. **Dock por estados:** `StatusDockViewModel` expone las zonas `Edition` (`Clean`/`Dirty`), `Compilation` (`NotCompiled`/`Running`/`Succeeded`/`Failed`) y `Execute` (`Unavailable` en la Fase 2A, atenuada). Las tres zonas tienen ancho mínimo reservado y están ancladas al borde izquierdo, de modo que cambiar de estado no reordena ni desplaza los controles. Los contadores `Errores` y `Advertencias` tienen `Visibility.Collapsed` cuando valen `0` y, al pulsarse, abren la paleta de incidencias filtrada por severidad en lugar de navegar al primer diagnóstico.
* **Consecuencias:** La iconografía del IDE es reproducible y auditable (cada glifo tiene nombre oficial, manifiesto y licencia), el gutter y el dock tienen una geometría estable y proporcional a la tipografía, y el IDE funciona con la misma iconografía tanto en MSIX como en las publicaciones desempaquetadas.

### Decisión 0015 — Orden causal y zona segura de la paleta de incidencias (2026-12-01)

* **Contexto:** El punto 5 del alcance de la Fase 2A (issue #45) pide un «buscador flotante de Errores / Advertencias (causa raíz → afectados)» que no tape la línea inspeccionada. La Fase 2A ya dispone de una superficie flotante propia para eso: la paleta de incidencias (`Controls/IncidentsPaletteOverlay.xaml`), con sus filtros **no escribibles** por tipo de incidencia (pestañas `Errores` / `Advertencias`, alternables con `Ctrl+Tab`) y sus correcciones rápidas. Crear un segundo buscador duplicaría esa superficie y añadiría un filtro de texto escribible que no está en el alcance.
* **Decisión:**
  1. **Una sola superficie:** el buscador causal **es** la propia `IncidentsPaletteOverlay`. No hay overlay, ViewModel ni modelo nuevos para el paso 3, ni comando `/problema` en la paleta de comandos: los contadores del `StatusDock` y `Ctrl+.` abren la misma paleta, filtrada por severidad cuando viene del dock (`OpenIncidentsPaletteMessage`).
  2. **Orden causal determinista:** la lista se ordena por fase (`FASM1xxx` → `FASM2xxx` → `FASM3xxx` → `FASM4xxx` → `FASM5xxx`; los `FASM` de fases posteriores y los códigos ajenos al catálogo van al final, en ese orden), después por severidad (error antes que advertencia) y por posición ascendente (archivo, línea y columna); el código y el mensaje solo intervienen como desempate, de modo que el orden es reproducible ante el mismo conjunto de diagnósticos.
  3. **Previsualización sin robo de foco:** `↑`/`↓`, el ratón y **un clic** seleccionan la incidencia y la **previsualizan**: el editor la revela en la zona segura y muestra su tarjeta de detalle, pero la paleta **no se cierra** y **conserva el foco** (el foco vuelve a su receptor de teclado tras cada clic). La confirmación es explícita: `Enter` o **doble clic** navegan a la incidencia, cierran la paleta y devuelven el foco al editor.
  4. **Zona segura calculada, no supuesta:** `CodeEditorControl` mide la posición real de la línea (misma medición `GetRect` del gutter) y calcula la **zona segura**: la parte del viewport que no cubre la caja flotante, cuya banda reserva el shell (`ReservedTopHeight` / `ReservedBottomHeight`) a partir de la geometría real del overlay. El anclaje normal sitúa la línea justo debajo de esa zona; si el scroll topa con `0` o con `ScrollableHeight`, el anclaje **se invierte** y la línea se ancla al borde inferior de la zona.
  5. **Inversión del anclaje de la superficie flotante:** si aun así la línea queda bajo la banda reservada (por ejemplo, la primera línea del documento, a la que no se puede subir el scroll), el editor pide invertir el anclaje de la caja flotante (de arriba abajo o al revés) y la línea se revela de nuevo con la banda nueva. La petición se hace una sola vez por diagnóstico para no entrar en bucle cuando las dos bandas se solapan.
* **Consecuencias:** el IDE ofrece una única superficie para recorrer los problemas de causa raíz a afectados, con desplazamiento en vivo del editor que mantiene siempre visible la línea inspeccionada, y sin superficies redundantes ni filtros de texto paralelos.

### Decisión 0016 — Iconografía vectorial oficial en lugar de la fuente MIT (2026-12-02)

* **Contexto:** La `Decisión 0014` introduce la iconografía del IDE mediante la fuente `FluentSystemIcons-Regular.ttf` (Microsoft, MIT) empaquetada con la aplicación. En las publicaciones desempaquetadas (`WindowsPackageType=None`) esa fuente no se dibuja: los `FontIcon` aparecen como cuadrados vacíos (□), mientras que en MSIX funcionan. El fallo no está en la licencia ni en el empaquetado, sino en WinUI 3 con fuentes tipográficas externas en aplicaciones sin identidad de paquete: la familia se resuelve (la URI `file://` es válida) pero los glifos no se rasterizan, y ninguna variante de la misma fuente lo evita (familia empaquetada, familia de respaldo del sistema o detección de la identidad de paquete). Además, la fuente no conserva la retícula de 20 × 20 con la que Microsoft diseñó los iconos: normaliza cada glifo dentro de la caja de avance, de modo que su tamaño óptico no coincide con el del SVG oficial.
* **Decisión:**
  1. **El trazo vectorial oficial sustituye a la fuente:** los iconos se dibujan con el atributo `d` de los SVG oficiales de «Fluent UI System Icons» del commit fijado `a3de63245b4fa49c30e20d9838593a105affe774` (MIT). `Models/FluentIcon.cs` conserva, por icono, el trazo oficial y su nombre oficial; `Models/FluentIconKind.cs` enumera los iconos disponibles. La fuente `.ttf`, `Services/FluentIconFont`, el recurso `FluentIconFontFamily` de `App.xaml` y su registro en `App.xaml.cs` se retiran: el IDE deja de depender de cualquier fuente de iconos y, con ello, MSIX y *unpackaged* dibujan exactamente lo mismo.
  2. **Un control único para todos los iconos:** `Controls/FluentIconView` deriva de `PathIcon` (hereda `Foreground` y el comportamiento de los iconos de WinUI) y expone `Icon` (`FluentIconKind`) y `Size` (DIP). El control construye una geometría propia por instancia, porque WinUI 3 no admite que dos elementos compartan la misma instancia de `Geometry` (microsoft/microsoft-ui-xaml#1874): la geometría compartida solo se dibujaría en el primer elemento que la usara. El catálogo, y no el XAML, es quien dice qué icono se dibuja.
  3. **Escala explícita, no heredada:** `Shape.Stretch` vale `None` por defecto, de modo que la geometría no se reescala al tamaño del elemento. `Services/FluentIconGeometry` interpreta el trazo oficial (subconjunto absoluto `M`, `L`, `H`, `V`, `C`, `Z`) y lo entrega ya escalado sobre la retícula de 20 × 20 unidades: el icono conserva sus proporciones y su tamaño óptico en cualquier DIP y en cualquier modo de empaquetado.
  4. **Verificación sobre el SVG, no sobre la `cmap`:** `Assets/Icons/verify-fluent-icons.ps1` contrasta el catálogo, el enum y el manifiesto reducido `Assets/Icons/FluentSystemIcons-Regular.used.json` (que incluye el trazo de cada icono), rechaza los glifos literales, las familias de iconos y los escapes `\uXXXX` fuera del catálogo, y con `-RefreshOfficial` descarga los SVG del commit fijado y los compara con el catálogo. La licencia MIT se conserva en `Assets/Icons/FluentSystemIcons-LICENSE.txt` y se empaqueta con la aplicación.
  5. **Icono propio del IDE:** `Assets/AppIcon.ico` es el icono de la aplicación, tanto en MSIX como en *unpackaged*. Lo lleva el `.exe` como `ApplicationIcon` (recurso de icono de Win32), de modo que aparece en la barra de tareas y en la lista de aplicaciones en ambos modos. El manifiesto MSIX **no lo declara**: `uap:VisualElements` solo admite `.png`, `.jpg` o `.jpeg` y los esquemas de MSIX no tienen ningún atributo `ApplicationIcon` (MakeAppx rechaza el paquete si se añade, tanto en `uap:VisualElements` como en `Application`), de modo que los emblemas del menú Inicio siguen siendo los PNG ya presentes. `MainWindow` aplica además el icono a la ventana con `AppWindow.SetIcon`, con la ruta real bajo `AppContext.BaseDirectory` cuando el archivo existe y, en MSIX, resolviéndolo desde el propio paquete (`ms-appx:///Assets/AppIcon.ico`).
  6. **El logotipo en la barra de título:** la barra de título personalizada muestra el logotipo de la aplicación (`Assets/AppTitleBarIcon.png`, 64 × 64 y transparente, derivado de `rsc/logo.png`) y no un glifo de Fluent. La URI `ms-appx:///` no vale fuera de un paquete, así que `MainWindow` carga la imagen por su ruta real junto al ejecutable y solo recurre al paquete cuando el archivo no está en el disco; el `.png` se copia a la salida y a la publicación, y se empaqueta en MSIX.
* **Consecuencias:** los iconos del IDE se ven igual en MSIX y en las publicaciones desempaquetadas, sin fuentes de iconos que licenciar ni que instalar; cada icono conserva el diseño oficial de Microsoft y es auditable contra el SVG del commit fijado; y el icono propio del IDE aparece en el título, en la barra de tareas y en la lista de aplicaciones en ambos modos de empaquetado.

### Decisión 0017 — Ejecución bare metal en QEMU desde el IDE (2026-12-03)

* **Contexto:** F2A dejó `Ctrl+B` / `/build` con compilación real, formateo predeterminado y estados de `Compilation`. `F5` / `/run` seguía siendo un stub y `StatusDock.Execute` mostraba un valor fijo. `FluentASM.Core` ya exponía `BareMetalBootImageBuilder` y el CLI ya sabía resolver QEMU y empaquetar la `.img`, mientras que #46 había retirado los toggles de formateo (`FormatOnBuild`, `/format al guardar`, `/format al compilar`).
* **Decisión:**
  1. **Una sola compilación por ejecución:** `/run` y `F5` reutilizan el mismo núcleo de build que `Ctrl+B`. No crean un segundo servicio de compilación ni vuelven a invocar `ProjectCompiler`. El formateo es siempre el comportamiento predeterminado y no se reintroducen preferencias retiradas.
  2. **Una sola puerta de operación:** formateo, guardado, escritura del `.x64`, empaquetado de la `.img` y lanzamiento quedan cubiertos por la misma exclusión mutua. Abrir otro proyecto invalida la operación en curso; antes de lanzar se comprueba que el proyecto capturado sigue activo.
  3. **Empaquetado sin releer disco:** `IdeBuildResult` conserva, solo en éxito, los bytes devueltos por el compilador. La `.img` se construye con `BareMetalBootImageBuilder.Build(...)`, se deriva de `project.OutputPath` con `Path.ChangeExtension(..., ".img")` y se escribe mediante temporal y sustitución atómica. No se usa una `.img` antigua como respaldo.
  4. **Contratos del CLI intactos:** `fluentasm run` conserva la ejecución en memoria de `InMemoryRunner`; `fluentasm boot-image` conserva su comportamiento, rutas, mensajes, códigos de salida y `-serial stdio`. El IDE usa `-serial mon:stdio` porque necesita COM1 y el Monitor QEMU en una consola interactiva.
  5. **`Execute` honesto:** los estados son `NotRun` («Sin ejecutar»), `Running` («En proceso»), `Launched` («Iniciada») y `Failed` («Fallida»). `Launched` solo significa que la consola aceptó el lanzamiento, no que el kernel haya arrancado ni terminado. Las advertencias de compilación no crean un estado de ejecución aparte.
  6. **Consola externa y errores esperados:** QEMU se busca en `PATH`, `%ProgramFiles%\qemu\`, `%ProgramFiles(x86)%\qemu\`, `%LocalAppData%\qemu\` y `C:\msys64\mingw64\bin\`, y se abre con `cmd.exe /s /k` en el directorio de la imagen. La ausencia de QEMU, un fallo de empaquetado o un error de lanzamiento se registran como información de infraestructura (`IDE-RUN`), no como diagnósticos `FASM` ni como excepciones internas. `/disasm` sigue descartado; `/terminal` y `/certutil` no se añaden en esta fase.
* **Consecuencias:** el IDE ejecuta exactamente el código que acaba de compilar, sin carreras entre build y lanzamiento, sin duplicar el empaquetador y sin afirmar un éxito del programa que no puede observar. El CLI mantiene sus contratos y la ejecución queda separada de la compilación tanto en la UI como en el registro de incidencias.

### Decisión 0018 — Proyecto de validación manual `fSample` (2026-12-03)

* **Contexto:** F2B necesita validar de extremo a extremo el flujo `F5` / `/run` (formateo, guardado, compilación, empaquetado `.img` y lanzamiento de QEMU) con un proyecto que produzca salida observable por COM1. `src/miCalculadoraCli` conserva su valor como ejemplo mínimo de compilación y llamada entre rutinas, pero no escribe por el puerto serie, así que una consola vacía no distingue un arranque correcto de un fallo silencioso. Los `samples` de `FluentASM.Sample` son entradas estables de las comprobaciones byte a byte del compilador y no deben usarse como banco de pruebas libre. El modo multi-proyecto con `.fworkspace` pertenece a F2C y todavía no está disponible.
* **Decisión:**
  1. **Un solo proyecto, no un workspace:** `src/fSample/` contiene un único proyecto (`fSample.fproj` + `sourcesCode.fasm`) pensado para abrirse y ejecutarse manualmente desde el IDE. No introduce `.fworkspace`, no agrupa varios proyectos y no se añade a `FluentASM.slnx`.
  2. **Ejemplo integral y observable:** el programa declara datos y una cadena ASCII terminada en NUL, usa una rutina con contrato (`imprimirCadena`), un bucle con direccionamiento indirecto, una llamada a `sumar`, aritmética, división, `Stack.push` / `pop` y salida por COM1 (`0x03F8`), y termina con `cpu.halt()`. La salida esperada es `FluentASM bare metal en QEMU` y `10 + 20 = 30`.
  3. **Separación de responsabilidades:** `src/miCalculadoraCli` se conserva sin cambios como ejemplo mínimo; `src/FluentASM.Sample/samples/` sigue siendo el banco estable de validación automática; `src/fSample/` es el banco manual de F2B.
  4. **Artefactos generados:** `fSample.x64` y `fSample.img` se generan con el flujo normal y quedan ignorados por `.gitignore` (`*.x64`, `*.img`); no se versionan binarios.
* **Consecuencias:** F2B dispone de una validación manual reproducible con salida visible en QEMU sin alterar los ejemplos existentes ni anticipar el modelo multi-proyecto de F2C; los samples automáticos y los ejemplos de usuario quedan claramente separados.

### Decisión 0019 — Multi-proyecto, roles `application`/`part` y publicación por composición de fuentes (2026-12-04)

* **Contexto:** La reserva de `FluentASM.Projects` de la Decisión 0013 planteaba F2C como una lista de proyectos independientes. Esa imagen no representa una aplicación real compuesta por varias partes: dos proyectos sin relación no validan una unidad de publicación, y un workspace con `core`, `additionOperation` y `subtractionOperation` exige distinguir qué proyecto es la aplicación y cuáles son partes internas. Además, la intuición de reutilizar binarios ya compilados no puede aplicarse directamente a los `.x64` actuales, que son imágenes finales sin exports, imports ni reubicaciones. El proyecto simple sigue necesitando un camino estable y no debe pasar por el publicador.
* **Decisión:**
  1. **Rol en cada `.fproj`:** se añade `kind = application | part`, con `application` como valor predeterminado para conservar la compatibilidad. Una `application` declara `entryPoint` y `output`; una `part` no declara salida ni entrada propia. El nombre y la raíz de cada fuente siguen coincidiendo con su propio `.fproj`.
  2. **Workspace como unidad de publicación:** el `.fworkspace` conserva una lista ordenada de `project = ...` y debe resolver exactamente una `application` y al menos una `part` en F2C. El orden de declaración gobierna la navegación. No se admiten dos aplicaciones por workspace en esta fase ni descubrimiento implícito de proyectos.
  3. **Publicación por composición de fuentes:** `WorkspacePublisher` selecciona, valida y ordena la aplicación y sus partes, reúne sus fuentes y solicita una única compilación. `ProjectCompiler` sigue siendo el compilador de proyecto único y el generador de los bytes; el publicador no escribe instrucciones por su cuenta. La aplicación produce un solo `.x64` y su `.img`; las partes no generan artefactos autónomos. Las llamadas entre proyectos se resuelven en esa compilación.
  4. **Visibilidad, no encapsulación binaria:** las partes son visibles para edición, navegación y diagnóstico, pero no se publican como aplicaciones. F2C no promete símbolos privados ni espacios de nombres: los choques entre proyectos se diagnostican como símbolos duplicados.
  5. **Proyecto simple intacto:** abrir un `.fproj` normal conserva `ProjectCompiler` → `BuildService` → `.x64` → `BareMetalBootImageBuilder` → QEMU. El publicador de workspace solo interviene en un `.fworkspace` multi-proyecto. Una `part` abierta fuera de su workspace se puede editar, pero no se publica ni se ejecuta como aplicación.
  6. **IDE sin pestañas:** la unidad de navegación es el proyecto. El selector vive en la zona de proyecto del `StatusDock` y muestra la lista de proyectos; `Ctrl+Tab` y `Ctrl+Shift+Tab` recorren proyectos en el orden declarado, con wrap. Las fuentes de un proyecto con varias fuentes se eligen en el mismo flyout y no participan en esos atajos. El estado de compilación y ejecución pertenece a la publicación, mientras el texto, undo, caret, scroll y diagnósticos se conservan por documento.
  7. **Contexto LSP de publicación:** el servidor de lenguaje debe analizar las fuentes que forman la publicación, no cada documento de forma aislada, para que `core` reconozca `sumar` y `restar` definidos en las partes. Los diagnósticos se filtran por URI de origen y `.editorconfig` se resuelve por documento. El análisis de documentos no asociados a un archivo conserva el respaldo actual.
  8. **Límite explícito frente a `.bin`:** F2C no crea Partes `.bin`, no enlaza `.x64` finales, no define exports/imports/reubicaciones y no implementa llamadas entre binarios cargados por el sistema. Para unir binarios ya preparados hará falta un formato de Parte y un enlazador en una fase posterior. No se debe renombrar un `.x64` a `.bin` para simular esa capacidad. La vista de auditoría del mapa de imagen se difiere a F2D y, con la publicación de F2C, mostrará el mapa único de la aplicación publicada.
  9. **Banco de validación:** F2C usa un workspace aislado `src/myCalculator/` con `core` como aplicación y `additionOperation` / `subtractionOperation` como partes. Se valida manualmente en el IDE y QEMU, no se añade a `FluentASM.slnx` y no altera `miCalculadoraCli`, `fSample` ni los samples automáticos.
* **Consecuencias:** F2C entrega una aplicación multi-proyecto funcional y coherente con la visión de partes internas, sin prometer un enlazador binario que todavía no existe. `FluentASM.Core` cambia de forma limitada para el rol del proyecto; `FluentASM.Build` gana el publicador; `FluentASM.Lsp` gana contexto de publicación; y el IDE conserva un único editor sin pestañas. La ruta futura hacia Partes `.bin` queda abierta y documentada, no implementada en esta fase.

### Decisión 0020 — Selector split del workspace, foco del dock y salida en la raíz de publicación (2026-12-04)

* **Contexto:** La primera versión del selector de F2C usaba un `DropDownButton`. Al pulsarlo, la devolución automática del foco al editor cerraba el menú antes de mostrarlo, y el control ocupaba espacio incluso sin documento abierto. La navegación necesita además dos acciones complementarias: avanzar rápidamente y elegir un proyecto concreto. Por otro lado, escribir `myCalculator.x64` dentro de `src/core/` atribuye el artefacto al proyecto de entrada aunque la unidad de publicación sea el workspace completo.
* **Decisión:**
  1. **Selector con dos acciones:** el proyecto/documento del `StatusDock` usa un `SplitButton`. El botón principal activa el siguiente proyecto del workspace con wrap, igual que `Ctrl+Tab`; la flecha abre el menú de proyectos y fuentes. Se usa `SplitButton`, no `ToggleSplitButton`, porque no existe un estado activado/desactivado que alternar. `Ctrl+Tab` y `Ctrl+Shift+Tab` se conservan.
  2. **Sin selector vacío:** el control y su separador asociado permanecen ocultos hasta que haya un documento real abierto. En un proyecto simple el botón principal no navega; el menú solo representa el documento actual. En un workspace ofrece ambas acciones.
  3. **El dock conserva su foco:** la devolución automática del foco al editor excluye los controles del dock y el menú del selector. Elegir proyecto o fuente sí devuelve el foco al editor después de activar el documento. La apertura de las paletas conserva su propia guarda y los atajos globales `Ctrl+/` (incluido `Ctrl+Shift+7`) y `Ctrl+.` tienen respaldo en el teclado de la página para no depender del control enfocado.
  4. **La salida pertenece a la raíz del workspace:** `FluentWorkspace.OutputPath` combina `WorkspaceDirectory` con `Application.OutputFileName`. La aplicación sigue declarando el nombre mediante `output`, pero `BuildService.PublishAsync` escribe el `.x64` junto al `.fworkspace`, y la `.img` se deriva allí mismo. No se escriben artefactos en `src/core/` ni en las partes al publicar el workspace.
  5. **Compatibilidad del proyecto simple:** `FluentProject.OutputPath` y el flujo de un único `.fproj` no cambian. Compilar la aplicación directamente fuera del workspace sigue escribiendo junto a su `.fproj`; la raíz del workspace solo gobierna la publicación multi-proyecto.
* **Consecuencias:** el banco `myCalculator` deja sus artefactos como `src/myCalculator/myCalculator.x64` y `src/myCalculator/myCalculator.img`. La navegación por clic y por teclado comparte el mismo orden de proyectos, el menú puede permanecer abierto sin parpadeos y el IDE no muestra un selector vacío al iniciar. La gramática de `.fworkspace` no necesita ninguna clave de salida nueva.

### Decisión 0021 — Vistas del dock de estado, identidad de proyecto y cierre seguro (2026-12-05)

* **Contexto:** El `StatusDock` mostraba `x64 Fluent` como arquitectura, un icono de carpeta abierta como identidad y un título de documento con extensión `.fasm` ficticia. El estado vacío dependía de `HasOpenDocument`, no existía una vista compacta y cerrar la ventana podía descartar documentos inactivos sucios de un workspace sin preguntar.
* **Decisión:**
  1. **Tres estados de presentación:** el dock distingue **Vacío** (solo `[📂] Abrir proyecto…`, que reutiliza el flujo de `Ctrl+O` / `/open`), **Proyecto simple** y **Workspace**. No existe el estado «documento suelto»: la unidad de trabajo es el proyecto y `sourcesCode.fasm` es una convención interna, no una identidad visible.
  2. **Dos vistas persistidas:** **Normal** muestra icono y texto; **Compacta** conserva iconos, contadores, cursor, codificación, fin de línea y arquitectura, y oculta las etiquetas de `Edition`, `Compilation`, `Execute` y `Formatear`. La vista se guarda en `ISettingsService` y se alterna con `/statusdock-view`.
  3. **Título real y suciedad sin asterisco textual:** el selector muestra `fSample` o `myCalculator › core`, nunca un nombre de archivo con `.fasm`. Los cambios pendientes se comunican con el icono `Asterisk`, el estado `Edition` y los ToolTips, que incluyen el número real de documentos sin guardar. El menú usa «· modificado» en lugar de `*`.
  4. **Zonas estables:** el dock mantiene tres columnas. A la izquierda se muestran, en este orden, la identidad del proyecto, `Edition`, `Compilation`, `Execute` y los contadores; el centro queda reservado y vacío; a la derecha se muestran formato, cursor, codificación, fin de línea y arquitectura. La identidad de un proyecto simple es estática; solo un workspace usa el `SplitButton`. Ninguna zona se reordena al cambiar de vista o de proyecto; solo cambia la visibilidad de las etiquetas.
  5. **Arquitectura honesta:** el badge muestra únicamente `[x64]`. El `.bin` es el binario nativo y no se presenta como arquitectura; su representación con los colores de `rsc/logo.png` queda para una superficie futura.
  6. **Cierre seguro:** cerrar el IDE con documentos sucios intercepta `MainWindow`, evita la reentrada y ofrece **Guardar todo / No guardar / Cancelar**. «Guardar todo» incluye los documentos inactivos del workspace; si el guardado falla, la ventana no se cierra.
  7. **Iconos oficiales:** se incorporan `FolderDocument` y `Asterisk` desde el commit fijado de Fluent UI System Icons, con `TextDensity` y `TextDescription` para la vista. El catálogo, el enum y el manifiesto se mantienen sincronizados.
* **Consecuencias:** el dock deja de inventar nombres de archivo y de arquitectura, la vista compacta gana espacio sin perder información esencial y el cierre ya no descarta trabajo silenciosamente. No cambian la paleta general del IDE, la publicación, el LSP ni la gramática de proyectos. El issue público de referencia es #52.

### Decisión 0022 — Auditoría de imagen por CLI y separación de las Partes `.bin` (2026-12-06)

* **Contexto:** F2C ya compone una aplicación desde sus partes, pero la publicación multi-proyecto solo estaba disponible desde el IDE y el CLI solo admitía `.fproj`. `ImageMap` e `ImageMap.Format()` ya existían y `fluentasm build <ruta.fproj> --map` permitía auditar proyectos simples. La propuesta 0014 separó dos trabajos distintos que el roadmap agrupaba como F2D: la auditoría de la imagen publicada y las Partes binarias reutilizables.
* **Decisión:**
  1. **Auditoría desde CLI:** `fluentasm build` acepta una ruta `.fproj` o `.fworkspace`. Un workspace se lee con `WorkspaceReader` y se publica con `WorkspacePublisher`, sin duplicar la composición en el CLI. Una extensión no admitida produce un error de uso.
  2. **Salida única y mapa fiel:** la publicación escribe únicamente la `.x64` de la aplicación en `FluentWorkspace.OutputPath` (la raíz del workspace). `--map` imprime `ImageMap.Format()` solo después de una publicación correcta y no altera bytes, ruta ni orden de composición. Si la lectura o la compilación fallan, no se escribe imagen ni se presenta un mapa como válido. El flujo `.fproj` conserva exactamente su comportamiento.
  3. **Sin vista de IDE ni correlación de origen:** no se crea un panel de auditoría en `FluentASM_IDE`, no se conserva `ImageMap` en `IdeBuildResult` sin un consumidor aprobado y no se añaden línea, archivo ni proyecto de origen a `ImageMap`. `/disasm` sigue descartado; `--map` describe la imagen del propio compilador.
  4. **Partes `.bin` diferidas:** contenedor, exports/imports, contratos de llamada, reubicaciones y enlazador estático quedan para una propuesta independiente cuando exista una necesidad demostrable. Renombrar un `.x64` a `.bin` sigue prohibido y no se implementa comunicación entre binarios cargados por el OS.
  5. **Validación automática:** `FluentASM.Sample` lee y publica `src/myCalculator` en memoria y comprueba determinismo, coherencia mapa ↔ bytes, presencia de `main`, `sumar` y `restar`, salida en la raíz del workspace, ausencia de artefactos en las partes y rechazo de un workspace inválido. No se crea ningún proyecto `*Tests.csproj`.
* **Consecuencias:** F2D entrega una capacidad comprobable y automatizable sin duplicar la presentación del mapa en la UI y sin prometer un enlazador binario que no existe. El issue público de referencia es #54.

### Decisión 0023 — Layout de imagen orientado a la CPU y mapa exacto (2026-12-06)

* **Contexto:** al auditar la imagen publicada de F2D se hizo evidente que el `.x64` incluía bytes que no eran ni instrucciones ni datos: un relleno de alineación a 16 bytes entre `.execute` y `.data`, y un salto inicial de 5 bytes cuando la rutina de entrada no era la primera. El objetivo de FluentASM es que un binario de arquitectura sea eficiente **para la CPU**, no para un cargador, un sistema operativo o una herramienta humana. Se fijó como criterio que todo byte del `.x64` tenga un propósito de ejecución y que la auditoría viva fuera del binario.
* **Decisión:**
  1. **Entrada en el offset 0:** la rutina configurada como `entryPoint` se emite primero. Las demás rutinas conservan el orden de declaración. Se elimina el prólogo de salto inicial y el caso `entradaTardia` pasa a validar la reordenación, no un salto.
  2. **Secciones contiguas:** `.execute` ocupa `[0, ExecuteSize)` y `.data` empieza exactamente en `ExecuteSize`. Se elimina la alineación fija a 16 bytes y el relleno `0x90` entre secciones.
  3. **Datos empaquetados:** los símbolos de `.data` se escriben en orden de declaración, sin alineación individual. Una alineación por dato solo se añadirá si una necesidad de rendimiento demostrada lo justifica y mediante una decisión propia.
  4. **La imagen no contiene metadatos:** ni cabecera, ni tabla de secciones, ni índice, ni símbolos, ni mapa. La CPU solo necesita instrucciones y datos; las referencias ya están resueltas en los bytes.
  5. **Mapa externo exacto:** `ImageMap` incorpora el tamaño total de la imagen. `--map` imprime secciones, símbolos e instrucciones para auditoría. La suma de secciones coincide exactamente con el tamaño del `.x64`, las secciones son contiguas y la entrada aparece en el offset 0.
  6. **Alineación intencional, no decorativa:** cualquier alineación futura deberá justificarse por rendimiento (por ejemplo, datos anchos o entradas de código caliente) y no se aplicará por convención general.
* **Consecuencias:** los bytes de los samples cambian (offsets RIP-relativos, tamaños y entrada), pero el comportamiento observable se conserva. La CPU empieza directamente en código útil, el fichero no contiene relleno oculto y el mapa permite explicar hasta el último byte. Renombrar o ampliar el `.x64` con un índice interno queda descartado; ese papel corresponde a un futuro contenedor de herramientas, no a la imagen ejecutable.

### Decisión 0024 — Fase 3: sintaxis común, descriptor por arquitectura e intrínsecos explícitos (2026-12-06)

* **Contexto:** el compilador ya emite x64 real y el lenguaje se define en una capa común (`FLUENT_SYNTAX.md`) con una implementación específica (`FLUENT_SYNTAX_X64.md`). Para incorporar ARM64 o RISC-V sin crear lenguajes distintos, hace falta separar lo portable de lo físico y fijar cómo se expone una capacidad exclusiva de una CPU.
* **Decisión:**
  1. **Un solo lenguaje:** no se bifurca la sintaxis por arquitectura. El núcleo común define estructura, `bit`/`byte`, contratos, diagnósticos y verbos comunes; cada arquitectura tiene su documento con registros, codificaciones, banderas, alineación y convención de llamada.
  2. **Descriptor de target:** el compilador consume una descripción por arquitectura (registros, porciones, verbos, encoding, flags, endianness, memoria, llamadas, layout e intrínsecos). El `.fproj` selecciona el target mediante `architecture`.
  3. **Intrínsecos explícitos:** una instrucción o recurso exclusivo se expone con un verbo documentado y diagnosticable. Si el target no lo soporta, se rechaza; no hay traducción silenciosa ni respaldo oculto que cambie el resultado observable.
  4. **Mismo resultado observable:** un programa escrito solo con el núcleo común debe producir el mismo resultado en todas las arquitecturas soportadas. La verificación se hace ejecutando cada imagen en su entorno real o emulado, no comparando bytes entre ISAs.
  5. **Imagen plana por target:** cada arquitectura conserva la regla de la Decisión 0023: entrada en el offset 0, secciones contiguas y mapa externo exacto.
  6. **LSP estándar:** la Fase 3 añade un host JSON-RPC 2.0 por stdio que reutiliza el mismo `DocumentStore`, los mismos proveedores y el mismo motor de formateo, sin depender de WinUI.
* **Consecuencias:** el estándar multi-arquitectura se extrae de implementaciones reales (x64 y una segunda ISA), no de una abstracción previa. El código que use intrínsecos deja de ser portable por diseño, mientras el núcleo común sigue siendo la vía recomendada. El detalle ejecutable vive en el plan local de Fase 3 (`plan-0005-fase3-multiarquitectura.md`).

### Decisión 0025 — Fase 4: Partes `.bin` componibles y autoalojamiento incremental (2026-12-06)

* **Contexto:** la publicación multi-proyecto de F2C compone fuentes, pero la reutilización binaria exige decidir qué contiene una Parte. Un `.x64` final no tiene exports, imports, reubicaciones ni información para recomponerse, así que no puede convertirse en Parte renombrándolo. Al mismo tiempo, la visión a largo plazo incluye formatos del ecosistema y un FluentASM que funcione sin sistema operativo previo.
* **Decisión:**
  1. **Una Parte es material componible:** debe transportar una representación que permita volver a componer y optimizar (fuente FluentASM o IR portable con contratos), junto con identidad, versión, target, dependencias y exports/imports. El código máquina con reubicaciones queda como modelo alternativo para cuando exista una necesidad real de enlazado rápido o distribución cerrada.
  2. **Renombrar un `.x64` a `.bin` sigue prohibido:** la imagen final es un producto cerrado para una CPU; la Parte es una pieza para herramientas y enlazado.
  3. **Formatos del ecosistema:** `.fproj` y `.fworkspace` binarios indexados, `fasm.fdoc` y `fasm_admin` se incorporan de forma versionada y validada, manteniendo la conversión con el texto simple legible.
  4. **Herramientas del ecosistema:** el IDE y las herramientas propias podrán escribir, compilar y depurar Partes y herramientas en FluentASM, sin convertirse en gestor de paquetes ni en sistema de equipos.
  5. **Autoalojamiento incremental:** el compilador actual en .NET sirve de bootstrap. La migración a FluentASM se hace por hitos verificables, con una ruta de recuperación si el compilador autoalojado falla.
  6. **Metadatos fuera de la imagen:** el contenedor y el mapa describen la composición; el `.x64` ejecutable sigue siendo instrucciones y datos.
* **Consecuencias:** la Fase 4 no promete un enlazador antes de tener un consumidor real ni convierte la imagen final en un contenedor. La ruta hacia Partes reutilizables y autoalojamiento queda abierta y documentada. El detalle ejecutable vive en el plan local de Fase 4 (`plan-0006-fase4-ecosistema-y-autoalojamiento.md`).

### Decisión 0026 — Contexto válido de las superficies del IDE y apertura por proyecto (2026-12-07)

* **Contexto:** el punto 1 de `idea-controles-sin-datos.md` detectó superficies que podían mostrarse sin datos reales: el editor y el gutter sin proyecto ni documento, la paleta de incidencias sin documento activo y la apertura de un `.fasm` suelto al margen de su proyecto. El IDE es un entorno de proyectos y no un editor de archivos sueltos; una opción que no puede aplicarse al contexto es ruido visual.
* **Decisión:**
  1. **Regla de UX:** una superficie u opción solo permanece visible si (a) ofrece una acción válida en ese estado, (b) es un anclaje que evita saltos de layout o (c) comunica un estado vacío explícito y veraz. Si no cumple ninguna de las tres, se oculta.
  2. **Editor y gutter:** sin proyecto o workspace válido no se muestra el editor ni el gutter. Al abrir un documento, el gutter conserva un ancho estable de 24 DIP para la fuente actual, con independencia de que haya diagnósticos: no se colapsa para evitar que el texto se desplace.
  3. **Estado vacío:** el área central muestra el logotipo y un mensaje de bienvenida con la acción válida (`Ctrl+O` o «Abrir proyecto…»). La acción se ofrece en el `StatusDock`; no se duplica un botón en la bienvenida.
  4. **Paleta de incidencias:** `Ctrl+.` no abre la paleta sin documento activo. El feedback de ese caso pertenece al punto 3 de la idea.
  5. **Paleta de comandos:** sigue siendo global sin proyecto (`/open`, `/statusdock-view` y ayuda). El filtrado por aplicabilidad pertenece al punto 3.
  6. **Apertura de `.fasm`:** se busca primero el `.fproj` que declara la fuente y después el `.fworkspace` que incluye ese proyecto; el workspace tiene prioridad. Si no se resuelve un contexto único, no se abre el editor y se informa. La resolución es determinista y prefiere workspace sobre proyecto único.
* **Consecuencias:** desaparece la edición de archivos sueltos en el IDE; un `.fasm` sin proyecto produce un mensaje contextual y, si ya hay un proyecto abierto, un diálogo informativo que no cierra el proyecto actual. El filtrado general de comandos y el feedback de comandos no aplicables quedan como deuda explícita del punto 3. El detalle ejecutable vive en `plan-0007-contexto-valido-superficies-ide.md` y el issue de la Decisión 0026.

### Decisión 0027 — Historial real y badges con datos en la paleta de comandos (2026-12-07)

* **Contexto:** el punto 2 de `idea-controles-sin-datos.md` detectó dos superficies de la paleta que presentaban datos inexistentes: «Más usados» rellenaba hasta cinco comandos aunque no hubiera historial, y el badge de atajo se dibujaba vacío cuando `Shortcut` no tenía valor. La Decisión 0026 exige que una superficie sin datos solo permanezca si ofrece una acción válida, es un anclaje de layout o comunica un estado vacío veraz; ninguna de las dos lo cumplía.
* **Decisión:**
  1. **«Más usados» solo con uso real:** la sección se construye únicamente con comandos cuyo contador de uso sea mayor que cero, ordenados por uso y, en empate, por orden del catálogo. El límite de cinco se mantiene. Sin historial no se dibuja la cabecera y la vista inicial empieza por `Todos`.
  2. **Historial de sesión:** el contador de uso no se persiste. Reiniciar el IDE reinicia el historial. Persistirlo exigiría una decisión propia y un almacenamiento de preferencias.
  3. **Badge de atajo con dato:** el badge se oculta cuando `Shortcut` está vacío. No se usa un placeholder (`—`, «Sin atajo»); si no hay atajo, el badge no existe.
  4. **Estados vacíos explícitos:** `Sin resultados` y `Sin símbolos` se conservan como mensajes veraces y no muestran badge de atajo.
* **Consecuencias:** la paleta no presenta historial inventado ni bordes vacíos; `Todos` sigue ofreciendo el catálogo completo sin duplicar los comandos ya mostrados en «Más usados». En el primer arranque no hay acceso rápido a cinco comandos, lo que se acepta porque `Todos` conserva todas las acciones. El detalle ejecutable vive en `plan-0008-paleta-comandos-sin-datos.md` y el issue de la Decisión 0027.

### Decisión 0028 — Gutter dinámico sin diagnósticos (2026-12-07)

* **Contexto:** la revisión del punto 1 de `idea-controles-sin-datos.md` comprobó que el carril de diagnósticos mantenía una franja vacía de 24 DIP a la izquierda del editor cuando el documento no tenía incidencias. La Decisión 0026 fijó ese ancho estable para evitar saltos, pero el resultado es espacio reservado sin información que desplaza el texto en todos los estados limpios.
* **Decisión:**
  1. **Sin diagnósticos:** la columna del gutter mide `0` y el carril se colapsa; el editor usa todo el ancho disponible.
  2. **Con diagnósticos:** el carril se abre con su ancho real, calculado desde la altura de línea de la fuente (24 DIP para la fuente actual), y el editor se desplaza a la derecha.
  3. **Al desaparecer la última incidencia:** el carril vuelve a colapsarse y el editor recupera el ancho completo.
  4. **Sin números de línea:** el carril sigue mostrando solo iconos de error o advertencia; su ancho se recalcula al cambiar el tema o el tamaño de fuente.
* **Consecuencias:** desaparece la franja vacía y el editor gana espacio en los documentos limpios; se acepta un desplazamiento de 24 DIP cuando aparece la primera incidencia. Las líneas largas que se envuelven pueden reajustarse al cambiar el ancho; se valida con una línea larga. Esta decisión reemplaza el punto 2 de la Decisión 0026 en lo relativo al ancho fijo. El detalle ejecutable vive en `plan-0009-gutter-dinamico-sin-diagnosticos.md` y el issue de la Decisión 0028.

### Decisión 0029 — Paleta de comandos y atajos según contexto (2026-12-07)

* **Contexto:** el punto 3 de `idea-controles-sin-datos.md` detectó que la paleta de comandos mostraba todo el catálogo sin consultar el contexto: sin proyecto aparecían comandos de edición, compilación y ejecución. Además, los mensajes de `/save`, `/build`, `/run` y `/events` se escribían en un `StatusText` que ningún control presentaba, y `/outline` no respondía cuando el documento no tenía símbolos.
* **Decisión:**
  1. **Contextos:** cada comando declara un contexto mínimo: `Always` (sin proyecto ni documento), `Document` (documento activo) o `Project` (proyecto o workspace). La ayuda y la referencia son siempre aplicables, pero no se mezclan con las acciones en la vista inicial.
  2. **Catálogo visible:** `/open`, `/statusdock-view` y `/events` pertenecen a `Always`; `/save`, `/format`, `/revalidate`, `/outline` y `/symbols` a `Document`; `/build` y `/run` a `Project`. La paleta oculta los comandos no aplicables en `Todos`, «Más usados» y el filtro. La ayuda y la referencia no son acciones ejecutables: se omiten en la vista inicial y solo aparecen al escribir en el filtro. `/events` usa el color de comando normal, no el tono pastel de advertencia.
  3. **Atajos:** un atajo de un comando no aplicable no se ejecuta. La comprobación es única y la consumen la paleta y el shell.
  4. **Feedback visible:** el `StatusDock` usa su columna central para mostrar `StatusText`, recortado con ToolTip completo y sin desplazar las zonas laterales. El texto arranca vacío y se oculta mientras no haya mensaje, para no mostrar un «Listo» fuera de contexto junto a «Abrir proyecto…». Los mensajes existentes de guardado, compilación, ejecución y sucesos dejan de ser invisibles.
  5. **Estados vacíos:** `/events` sin sucesos muestra `Registro de sucesos vacío.`; si el registro existe pero otro proceso lo bloquea, muestra `No se pudo leer el registro de sucesos.` sin lanzar. `/outline` sin símbolos muestra `El documento no tiene símbolos.`
  6. **Documento y proyecto:** se mantienen como contextos separados aunque hoy el documento implique proyecto, porque un proyecto puede existir sin documento activo y `/build` y `/run` siguen siendo válidos en ese estado.
* **Consecuencias:** la paleta solo ofrece acciones que el contexto puede aplicar; los atajos no fallan en silencio; el centro del dock comunica el estado cuando existe un mensaje y queda limpio cuando no. El usuario debe abrir un proyecto para recuperar los comandos ocultos. El log de sucesos se lee compartiendo el archivo con el escritor, de modo que consultarlo no interrumpe el IDE. El detalle ejecutable vive en `plan-0010-paleta-comandos-por-contexto.md` y el issue de la Decisión 0029.

### Decisión 0030 — Paleta de incidencias sin diagnósticos (2026-12-07)

* **Contexto:** el punto 4 de `idea-controles-sin-datos.md` detectó que `Ctrl+.` abría la paleta de incidencias con la lista vacía cuando el documento no tenía errores ni advertencias. Al colapsarse ambas pestañas, la cabecera quedaba sin título y el pie anunciaba atajos inaplicables. Sin documento, el atajo era silencioso, y con una sola lista disponible la pista de `Ctrl+Tab` seguía visible. La Decisión 0026 exige que una opción solo permanezca si ofrece una acción válida, es un anclaje de layout o comunica un estado vacío veraz.
* **Decisión:**
  1. **Puerta de entrada:** `Ctrl+.` no abre la paleta si no hay documento activo ni si el documento no tiene errores ni advertencias. En ambos casos el `StatusDock` muestra el motivo: `No hay documento activo.` o `No hay incidencias en el documento activo.`
  2. **Sin superficie vacía:** `Open()` comprueba los contadores y devuelve `false` con `0/0`; ninguna ruta (atajo, contador del dock o mensaje) puede abrir la paleta vacía. Si la paleta está abierta y desaparece la última incidencia, se cierra y el dock comunica el estado. El aviso se retira en cuanto vuelven a aparecer incidencias.
  3. **Pie veraz:** la pista `Ctrl+Tab` solo se muestra cuando ambas listas tienen contenido. `Esc` y los atajos de navegación permanecen porque la paleta solo se abre con al menos una incidencia.
  4. **Estado vacío único:** se retiran `EmptyMessage` y `EmptyMessageVisibility`; el estado vacío veraz vive en el centro del `StatusDock`, ya habilitado por la Decisión 0029.
  5. **Contadores del dock:** siguen abriendo la lista de su severidad; si esa lista está vacía, se abre la otra.
* **Consecuencias:** desaparece la paleta sin datos y sus atajos inaplicables; el usuario sabe si no hay documento o si el documento está limpio por el mensaje del dock; `Ctrl+.` deja de fallar en silencio; la paleta se cierra sola cuando se corrige la última incidencia. Se pierde la confirmación dentro de la paleta, que pasa al dock. El detalle ejecutable vive en `plan-0011-paleta-incidencias-sin-diagnosticos.md` y el issue de la Decisión 0030 (#66).

### Decisión 0031 — Retirada del gutter de diagnósticos (2026-12-07)

* **Contexto:** la validación de la Decisión 0030 confirmó que el gutter seguía sin ser fiable con errores arbitrarios: el icono podía quedar desalineado respecto al subrayado y el carril arrastraba un retardo perceptible al desplazarse con la rueda o el teclado. La posición depende de una medición de `ITextRange.GetRect` y de un segundo `ScrollViewer` sincronizado con el del `RichEditBox`, lo que añade dos fuentes de desfase sin aportar información que el usuario no reciba ya del subrayado y del `StatusDock`.
* **Decisión:**
  1. **Sin carril:** se elimina el gutter completo: columna, `ScrollViewer`, `ItemsControl`, iconos, sincronización de scroll, modelo `DiagnosticGutterItem` y sus recursos de tema. El editor ocupa todo el ancho disponible en todos los estados.
  2. **Diagnóstico en el texto:** el error o la advertencia se comunica con el subrayado del rango (`DiagnosticAdorner`) y con la tarjeta de detalle al navegar a la incidencia.
  3. **Diagnóstico en el dock:** los contadores y los mensajes del `StatusDock` siguen siendo la superficie de resumen y el punto de entrada a la paleta de incidencias.
  4. **Sin pérdida de navegación:** se conserva la medición de la posición real del texto para desplazar el editor hasta la línea revelada y anclar la tarjeta; ya no alimenta ningún icono.
* **Consecuencias:** desaparecen el desfase y el retardo del carril; el editor gana 24 DIP de ancho y se elimina una suscripción y un ciclo de layout por cada cambio de diagnósticos. Se pierde la señal visual en el margen, que queda cubierta por el subrayado y el dock. Esta decisión reemplaza la Decisión 0028 y el punto 2 de la Decisión 0026 en lo relativo al gutter. El detalle ejecutable vive en `plan-0012-retirada-gutter.md` y en el issue de la Decisión 0030 (#66).

### Decisión 0032 — Medición de posición para revelar diagnósticos (2026-12-07)

* **Contexto:** al navegar desde la paleta de incidencias con `Enter`, la línea se seleccionaba pero el editor no siempre la dejaba a la vista. La medición usaba `ITextRange.GetRect` con `PointOptions.AllowOffClient` y después sumaba el `VerticalOffset` del editor, suponiendo que el rectángulo venía en coordenadas de la vista. La comparación de dos desplazamientos distintos demostró que, con esas opciones, `rect.Y` ya está expresado en el contenido del documento: sumarle el offset duplicaba el desplazamiento y llevaba el destino al final del documento en cuanto el editor estaba desplazado.
* **Decisión:**
  1. **Sin sumar el offset:** la posición vertical de una incidencia es `rect.Y` más el relleno superior del editor; el `VerticalOffset` no se suma.
  2. **Medición estable:** la posición de una misma línea es la misma con el editor al inicio o desplazado, lo que permite revelar cualquier incidencia desde cualquier posición.
  3. **Zona segura intacta:** se conserva el cálculo de banda reservada por la paleta y la inversión de anclaje cuando la línea no cabe en la zona segura; solo cambia el origen de la coordenada medida.
* **Consecuencias:** la paleta y `Enter` desplazan el editor a la línea correcta en cualquier posición del documento; desaparece el salto al final que dejaba la incidencia fuera de la vista. El subrayado, la tarjeta de detalle y el `StatusDock` no cambian. Esta decisión corrige el punto 7 de la Decisión 0014 en lo relativo a la suma del desplazamiento compartido. El detalle ejecutable vive en el issue de la Decisión 0030 (#66).

### Decisión 0033 — Quick Info de IntelliSense por tipo y metadatos sin relleno en la IDE (2026-12-08)

* **Contexto:** el punto 5 de `idea-controles-sin-datos.md` detectó que la tarjeta de `IntelliSenseOverlay` presentaba como metadatos reales valores que no lo eran: `CompletionItem.FromLsp()` rellenaba `Inputs`/`Modifies`/`Returns` con `Ninguno`/`Ninguno`/`void` y `FlagsAffected` con `Ninguna` cuando faltaba la metadata; `HasDocumentation` era verdadero con solo existir metadata; y las cuatro filas «Entradas / Modifica / Retorna / Banderas» aparecían también en registros, directivas, etiquetas y diagnósticos, donde no son semántica de operación. El fallback del IDE casi nunca se ejecutaba porque el LSP adjunta metadata a todos los ítems: el origen era el contrato, que obliga a rellenar `Inputs`, `Modifies` y `Returns` con cadenas no nulas. La IDE se corrige ahora; el contrato se traslada a la Fase 3 (`plan-0005` 3B.1) porque depende del descriptor de target y del host JSON-RPC.
* **Decisión:**
  1. **Quick Info:** la tarjeta se abre cuando hay una firma real, detalle, documentación o alguna fila de operación con valor. `HasDocumentation` significa texto de documentación real; `HasQuickInfo` decide la superficie.
  2. **Filas por tipo:** las cuatro filas solo se evalúan en operaciones (`Method` = verbo, `Function` = rutina). En el resto de tipos se ocultan, junto con el separador.
  3. **Valores ausentes:** una fila solo se muestra si su valor no está vacío. `CompletionItem.FromLsp()` deja de asignar `Ninguno`/`void`/`Ninguna` cuando falta la metadata; la ausencia es cadena vacía.
  4. **Verbos:** `Retorna: void` se oculta; un verbo es una sentencia y la firma ya lo describe. Si el LSP declara un retorno real, la fila aparece.
  5. **Rutinas:** se muestran `Entradas`, `Modifica` y `Retorna`; `Banderas` se oculta cuando el LSP no la declara.
  6. **Taxonomía:** la IDE no define los grupos; consume `Category` y `Kind` del LSP. Se refinará cuando `FLUENT_SYNTAX` esté completo.
  7. **LSP diferido:** `FluentItemMetadata` y los productores no cambian en este ciclo; el contrato con ausencia explícita queda en `plan-0005` 3B.1.
* **Consecuencias:** desaparecen de la tarjeta los metadatos inventados con el contrato actual; la tarjeta se acerca al Quick Info de Visual Studio; la IDE queda preparada para recibir valores reales sin cambios. El LSP sigue enviando rellenos a clientes externos hasta 3B.1, y la tarjeta depende de que `Method`/`Function` sigan siendo operaciones. El detalle ejecutable vive en `plan-0013-tarjeta-intellisense-por-tipo.md` y en el issue #69.

### Decisión 0034 — Tarjeta de diagnóstico deshabilitada temporalmente (2026-12-10)

* **Contexto:** durante la revisión manual de la Decisión 0033 (#69) la tarjeta de `DiagnosticAdorner` resultó invasiva. Se abre con `FlyoutShowMode.Standard` y contiene el botón de corrección rápida, por lo que puede llevarse el foco del editor y cortar la escritura. Además, `ShowAtCaret()` se ejecuta al final de cada cambio de selección: si el caret sigue dentro del diagnóstico, la tarjeta reaparece después de pulsar `Esc`. Ese mismo foco es el que necesita IntelliSense para aceptar sugerencias, así que la tarjeta puede interrumpir el completado. La validación UI/UX del IDE necesita un editor predecible, sin superficies automáticas que secuestren el foco.
* **Decisión:**
  1. **Sin tarjeta:** se deshabilita en todas sus rutas (hover, caret y previsualización de la paleta) mediante el interruptor `FlyoutEnabled` de `DiagnosticAdorner`.
  2. **Subrayado intacto:** errores y advertencias conservan su estilo y color en el texto.
  3. **Paleta intacta:** `Ctrl+.` sigue listando incidencias con código, mensaje y ubicación; `Enter` sigue navegando; la previsualización sigue desplazando el editor dentro de la zona segura, sin tarjeta.
  4. **Dock intacto:** contadores, tooltip y apertura filtrada no cambian.
  5. **Correcciones rápidas:** se aplican desde la paleta; no se pierde la acción.
  6. **Reversible:** reactivar la tarjeta es cambiar `FlyoutEnabled` a `true`.
* **Consecuencias:** se pierde la consulta de detalle al pasar el puntero o mover el caret; la información sigue disponible en la paleta y el resumen en el dock. La escritura y el IntelliSense dejan de competir con la tarjeta. La reactivación exige una superficie que no robe el foco, que no reaparezca tras `Esc` y que no se abra en cada cambio de selección. El detalle ejecutable vive en `plan-0014-deshabilitar-tarjeta-diagnostico.md` y en el issue #70, sub-issue de #69.

### Decisión 0035 — Creación de proyectos y workspaces desde el CLI (2026-12-20)

* **Contexto:** `FluentASM.Build` compila `.fproj`/`.fworkspace` y `FluentASM.Projects` lee el texto simple, pero no existía ninguna forma soportada de producirlo: los ejemplos del repositorio están escritos a mano. Un `.fproj` válido exige `name` igual al nombre del archivo en camelCase, una única `kind = application` con `entryPoint`/`output` y partes sin ellos; un `.fworkspace` exige rutas `src/<proyecto>/<proyecto>.fproj`, al menos una parte y arquitectura compartida. `plan-0006` §4A necesita además un serializador de texto canónico del que partir para convertir los formatos a binario.
* **Decisión:**
  1. **Generadores en `FluentASM.Projects`:** `ProjectScaffold` y `WorkspaceScaffold` escriben el texto simple y el CLI solo traduce argumentos y presenta el resultado. La creación queda en una única superficie reutilizable por el futuro comando del IDE.
  2. **Sin sobrescritura:** si el destino existe, se emite `FASM2202` y no se escribe nada. Nombres, entrada, salida y lista de partes se validan antes de crear el primer archivo.
  3. **Plantilla mínima que compila:** proyecto simple y parte usan solo `.execute(...)` y `.initialize()`, las secciones obligatorias; `.data` es opcional y no se incluye. La aplicación define `main` y cada parte `<nombre>Run`, de modo que la composición no choca símbolos.
  4. **CLI:** `fluentasm new <nombre> [--arch x64] [--entry <rutina>] [--output <archivo.x64>] [--dir <carpeta>]` y `fluentasm new workspace <nombre> --app <nombre> --part <nombre>...`. La salida es determinista: orden fijo, LF, UTF-8 sin BOM y sin marcas de tiempo.
  5. **Diagnósticos `FASM2201`–`FASM2206`:** rango propio de la creación, separado de `FASM20xx` (`.fproj`) y `FASM21xx` (`.fworkspace`): nombre inválido, destino existente, nombre duplicado, falta de parte, arquitectura no soportada y fallo de escritura.
  6. **Validación en `FluentASM.Sample`:** genera proyecto simple y workspace en directorios temporales, los relee, compila o publica en memoria, comprueba determinismo y rechazo de sobrescritura. No se crea proyecto de tests.
  7. **Límite con Fase 4:** no se crean Partes `.bin`, exports/imports ni `fasm_admin`. El generador de texto es la base canónica de la conversión texto ↔ binario de `plan-0006` §4A; el comando de IDE «Nuevo proyecto…» queda para una decisión propia.
* **Consecuencias:** `fluentasm new` y `fluentasm new workspace` producen proyectos que se leen, compilan y publican sin edición manual. Los diagnósticos de creación no se confunden con errores de archivo. El detalle ejecutable vive en `plan-0010-creacion-de-proyectos.md`.

### Decisión 0036 — `copy` unificado con extensión a ceros y retirada de `copyUnsigned` (2026-12-21)

* **Contexto:** `copy` exigía anchos iguales (`FASM3022`) y la carga de una fuente más angosta en un registro más ancho quedaba exclusivamente en `copyUnsigned` (`MOVZX`). Ese verbo venía de la pareja `copyUnsigned`/`copySigned`; al retirarse las operaciones con signo, el adjetivo «unsigned» dejó de contrastar con nada y sugería una operación con signo inexistente. Además, x86-64 ya pone a cero los 32 bits altos al escribir un registro de 32 bits: tratar 32→64 distinto de 8/16→64 era una excepción innecesaria a la regla arquitectónica. En `src/fSample` la impresión de `hola` dependía de cargar bytes sueltos en un registro de 64 bits y el análisis mostró que `copy` con igual anchura no podía expresarlo sin `copyUnsigned`.
* **Decisión:**
  1. **Un solo verbo de transferencia:** `copy` sustituye funcionalmente a `copyUnsigned`. `copyUnsigned` se retira de `VerbCatalog`, `FlowValidator`, del codificador y de la metadata del catálogo; `Movzx` legacy y `copyUnsigned` se diagnostican como nombres legacy/descartados (`FASM3012`) sugiriendo `copy`.
  2. **Cargas a registro:** si la fuente es más angosta que el destino, `copy` rellena con ceros la parte alta. 8→16/32/64 y 16→32/64 emiten `MOVZX` (`0F B6`/`0F B7`, con `REX.W` cuando el destino es de 64 bits); 32→64 emite `MOV r32, r/m32` porque la arquitectura ya pone a cero los 32 bits superiores; igual anchura emite `MOV` normal.
  3. **Sin truncamiento silencioso:** si la fuente es más ancha que el destino registral, `copy` emite `FASM3022` y no genera imagen. El validador de tipos decide el ancho y el codificador vuelve a comprobar que la fuente quepa antes de emitir bytes.
  4. **Almacenes (registro → memoria):** la capacidad del destino manda y la fuente debe caber en ella (`FASM3022` si no cabe). Si la fuente es más angosta, se escriben solo sus bytes en memoria; no se rellena el resto con ceros (para eso existe `fillBlock`). El codificador usa el ancho de la fuente, no el de la capacidad, para no escribir bytes de más.
  5. **Regla x86-64 generalizada:** la extensión con ceros forma parte de `copy` como una sola regla y no como una excepción por ancho; no se reintroducen `copySigned` ni operaciones con signo.
  6. **Validación y documentación:** `FLUENT_SYNTAX_X64.md` y `FLUENT_SYNTAX.md` describen `copy` como único verbo de transferencia; `FluentASM.Sample` cubre la extensión 8/16→64 y 32→64 (bytes esperados y ejecución en CPU real), el almacén parcial, `FASM3022` por fuente más ancha o que no cabe y el rechazo de `copyUnsigned`.
  7. **Alcance:** el cambio se limita a `FluentASM.Core`, `FluentASM.Build`, `FluentASM.Compiler`, `FluentASM.Projects`, `FluentASM.Sample` y documentación; no modifica `FluentASM_IDE*` ni `FluentASM.Lsp`.
* **Consecuencias:** desaparece un verbo redundante y su nombre engañoso; `copy` aplica la misma regla de extensión que la CPU usa entre 32 y 64 bits y rechaza explícitamente cualquier truncamiento. El detalle ejecutable vive en `FLUENT_SYNTAX_X64.md` §5 y en los samples `copy*.fasm`.

### Decisión 0037 — Magnitudes y `cpu` en minúsculas, `add(bit:N)`, `bitExtract` y descriptor de CPU (2026-12-23)

* **Contexto:** el rediseño de memoria dejaba la superficie del lenguaje con magnitudes en `PascalCase` (`Bit:N`, `Byte:N`) y la unidad de control `Cpu`, en tensión con el resto de nombres canónicos en minúsculas (`gprN`, `frf`, `ipr`, `port.comN`). Además, dos huecos del catálogo impedían expresar patrones bare metal básicos: no se podía sumar una constante de compilación a un registro (los literales en `.execute` son `FASM2007` y `increment()` solo suma 1) ni extraer un campo de bits con posición dinámica (las porciones `:` son fijas en compilación y `SHR` por `CL` choca con `gpr1`, contador de `flowLoop`). El conjunto de instrucciones se define a partir de la documentación de arquitectura (Intel SDM/AMD APM), no del emulador: QEMU es herramienta de pruebas y se configura con `-cpu max` para aproximar la ISA, pero los huecos del emulador se documentan sin recortar el lenguaje.
* **Decisión:**
  1. **Magnitudes y `cpu` en minúsculas:** los nombres canónicos son `bit`, `byte`, `kiloBit`…`teraByte` y `cpu`. Las formas legacy (`Bit`, `Byte`, …, `Cpu`) están prohibidas y se diagnostican con `FASM3012` y sugerencia al nombre canónico; el léxico las tokeniza como magnitud/unidad canónica para conservar un solo diagnóstico claro. `Stack` conserva su `PascalCase` histórico. Los miembros internos de C# (`MagnitudeKind.Bit`, `RegisterUnit.Cpu`) no cambian: solo se renombra la superficie del lenguaje.
  2. **`add(bit:N)`:** forma inmediata de `add` con `ADD r/m, imm8` (`83 /0 ib` con `REX.W` cuando el registro es de 64 bits). `bit:N` es cantidad, no ancho (coherente con `shiftLeft(bit:N)` y `testBit(bit:N)`); el rango es `bit:1`…`bit:127` (`FASM3024` fuera de él) y las banderas se actualizan igual que en `add` entre registros.
  3. **`bitExtract<bit:N>(from origen start posicion)`:** extrae al destino un campo de `N ∈ {8, 16, 32}` bits del origen empezando en la posición (en bits) que indica un registro; el destino recibe los `N` bits y ceros en el resto, y `origen`/`posicion` no cambian (`frf` tampoco). Los tres operandos son registros completos `gpr0`–`gpr15` (`FASM4001` con porción `:`; `FASM3024` con ancho inválido). La posición envuelve mod 64 (Seguridad Tipo 1, documentada). En x64 emite la secuencia fija `SHRX` (VEX `C4 … F2 0F38 W1 F7 /r`, BMI2) + zero-extend unificado (`MOVZX r64, r8`/`MOVZX r64, r16`/`MOV r32, r32`). `from`/`start` son palabras contextuales reservadas.
  4. **Descriptor de CPU en `.fproj`:** las claves `cpu = baseline | haswell | max` y `features = bmi1,bmi2,avx2` describen el nivel de características de ISA del target (valor desconocido: `FASM2022`). Sin declararlo se asume `baseline` (x86-64 base, sin BMI2). `bitExtract` se gatea contra BMI2: sin la característica el compilador rechaza con `FASM4027` y **no emula** la instrucción. El descriptor viaja por `FluentProject.CpuTarget` → `SemanticAnalyzer.Analyze(…, target)` → validadores; el arnés de samples compila con `CpuTarget.Max`.
  5. **Advertencia `gpr2` (`FASM4028`):** el codificador emite `MOV DX, imm16` para `port.com1`/`port.com2` (dirección > `0xFF`) y pisa `gpr2`; si la posición de `bitExtract` es `gpr2` y la rutina usa puertos se emite una advertencia (único diagnóstico de severidad `Warning` del compilador hasta ahora).
  6. **QEMU `-cpu max` con fuente de verdad compartida:** los tres lanzadores (CLI `--qemu`, IDE `QemuRunnerService` y arnés `RunQemu`) pasan `-cpu max` desde `FluentASM.Core.Execution.QemuRuntime`. Se descartan `-machine q35`, `-m 4G`, `-smp 4` y `-enable-kvm`/`-cpu host` (KVM es solo Linux y ataría el target a la CPU del anfitrión).
  7. **Validación:** bytes exactos y determinismo de `SHRX`/`ADD imm8` (incluido `gpr8`–`gpr15` vía VEX/REX) en `FluentASM.Sample` (`bitExtractDemo`), ejecución en CPU real del anfitrión y arranque bare metal en QEMU con `-cpu max` que emite `hola` por COM1 (`bitExtractSerial`), negativos de ancho, operando, target sin BMI2 e inmediato fuera de rango, y magnitud legacy. La codificación de `SHRX` se contrastó byte a byte con NASM (`shrx rax, rbx, rcx` → `C4 E2 F3 F7 C3`).
* **Consecuencias:** la superficie del lenguaje es uniforme en minúsculas y el catálogo cierra los huecos de constantes y posición dinámica sin corchetes ni registros auxiliares; el gateo por descriptor hace que el lenguaje sea portable por construcción (cada arquitectura declara sus características) y QEMU queda configurado para ejecutar todo lo que el compilador emite. El detalle ejecutable vive en `FLUENT_SYNTAX_X64.md` §5.2–§5.3, §7.6 y §8, y en `proposal-0037-bitExtract.md`.

### Decisión 0038 — E/S explícita por puertos (`port.outputIO` / `port.inputIO`) y catálogo por ancho (2026-12-24)

* **Contexto:** la forma `port.com1.copy(gpr0:8)` ocultaba la emisión de `MOV DX, imm16` antes de `OUT DX, AL`, pisando `gpr2` sin que apareciera en el código (lo que obligó a crear la advertencia `FASM4028`) y repitiendo `MOV DX` en cada iteración de un bucle. Además, x64 distingue puertos de 1 byte (`imm8`, `0x00`–`0xFF`) de puertos de 2 bytes (`DX`, `0x0100`–`0xFFFF`), siempre con `gpr0:8`/`:16`/`:32` (`AL`/`AX`/`EAX`) como dato.
* **Decisión:**
  1. **Verbos explícitos:** `port.outputIO(address <addr> value <src>)` (`OUT`) y `port.inputIO(address <addr> into <dst>)` (`IN`) sustituyen a `port.<nombre>.copy(...)` y `gpr0:N.copy(port.<nombre>)`. `address`, `value` e `into` son palabras clave contextuales.
  2. **Dirección según ancho físico:** `<addr>` acepta `gpr2:16` (para puertos de 1 o 2 bytes cargados previamente con `gpr2.copy(port.X)` o `gpr2:16.copy(port.X)`) o directamente un puerto del catálogo de **1 byte (`<= 0xFF`)** como `port.pic1` (`imm8`, sin tocar `gpr2`). Pasar un puerto de 2 bytes (`port.com1`, `port.com2`) directo a `address` se rechaza con `FASM4001` y sugerencia de cargarlo en `gpr2`. El catálogo crece a 13 puertos con dirección, ancho (`byte:1`/`byte:2`) y descripción hardware (`PortCatalog`/`LanguageCatalog.Ports`).
  3. **Dato en `gpr0` y Seguridad Tipo 1:** `value` e `into` solo admiten `gpr0:8`, `gpr0:16` o `gpr0:32`. `inputIO` marca esa porción de `gpr0` como escrita; `address gpr2:16` exige que `gpr2` esté cargado (`FASM5006`) y no invalidado por `flowCall` (`FASM5003`), y nunca se modifica implícitamente por el puerto.
  4. **Una instrucción, un opcode:** el codificador emite únicamente `E4`–`E7` o `EC`–`EF` (con `0x66` en `:16`), sin `MOV DX` oculto. Se retira `FASM4028`; la forma anterior `port.<nombre>.copy(...)` / `.copy(port.<nombre>)` pasa a `FASM3012` con Quick Fix de migración. `gprN.copy(port.X)` queda como carga explícita de la dirección (`MOV rN32, imm32` con cero-extensión; `:16` con prefijo `0x66`; `:8` solo para puertos de 1 byte, `FASM3022` si no caben).
  5. **LSP e IntelliSense desde `LanguageCatalog`:** tras `port.` se ofrecen `outputIO`/`inputIO`; tras `address ` solo se sugieren `gpr2:16` y los puertos de 1 byte; tras `value`/`into`, solo `gpr0:8/16/32`; dentro de `copy(port.` se sugiere todo el catálogo con su ancho en bytes. El hover de cada puerto muestra dirección, ancho físico, modo de uso y descripción hardware. El LSP aporta Quick Fixes para migrar la sintaxis anterior o extraer la carga a `gpr2`.
  6. **Validación:** las 12 variantes de `OUT`/`IN` (inmediato y `DX`, 8/16/32 bits) byte a byte en `portIoDemo.fasm`, más `gpr2.copy(port.com1)` (`BA F8 03 00 00`) y `gpr2:16.copy(port.com1)` (`66 BA F8 03`); negativos de puerto de 2 bytes en `address`, `address` inválido, dato fuera del acumulador, `gpr2` sin cargar (`FASM5006`), `gpr2` invalidado tras `flowCall` (`FASM5003`) y formas legacy (`FASM3012`); arranque real en QEMU con `-cpu max` de `serialBareMetal` (`A`) y `bitExtractSerial` (`hola`) por COM1 con `gpr2` cargado una sola vez antes del bucle.
* **Consecuencias:** desaparecen las escrituras ocultas en `gpr2` y la advertencia `FASM4028`; los bucles por puerto serie cargan `gpr2` una sola vez fuera del ciclo; y el código `.fasm` refleja exactamente las instrucciones `IN`/`OUT` ejecutadas por x64. El detalle ejecutable vive en `FLUENT_SYNTAX_X64.md` §5.6 y en `proposal-0038-port-io.md`.

### Decisión 0039 — `bitExtract` con `control` y retirada del descriptor de CPU (2026-12-24)

* **Contexto:** la palabra contextual `start` de `bitExtract` (Decisión 0037) resultó ambigua frente a la terminología de `BEXTR`; y el descriptor de CPU en `.fproj` (`cpu`/`features`, con `bitExtract` gateado contra BMI2 y `FASM4027`/`FASM2022`) obligaba a declarar `cpu = max` en cada proyecto aunque el entorno de ejecución ya está estandarizado: los tres lanzadores de QEMU pasan `-cpu max` desde `QemuRuntime` (Decisión 0037, punto 6).
* **Decisión:**
  1. **`control` sustituye a `start`:** la sintaxis canónica es `destino.bitExtract<bit:N>(from origen control posicion)`; `control` pasa a palabras contextuales reservadas junto con `from`. Escribir `start` produce un diagnóstico dedicado que señala el renombrado. No se conserva `start` como alias: el verbo se estrenó el día anterior y no hay código compatible que proteger. La codificación (`SHRX`+zero-extend) no cambia.
  2. **ISA completa por defecto:** el compilador asume siempre el máximo nivel de características (equivalente a QEMU `-cpu max`); no existe gateo por descriptor. Se retiran las claves `cpu`/`features` del `.fproj` (escribirlas produce "Clave desconocida"), el tipo `CpuTarget`/`CpuFeature`, los diagnósticos `FASM2022` (`ProjectCpuInvalid`) y `FASM4027` (`CpuFeatureUnsupported`) y el parámetro `target` de `SemanticAnalyzer.Analyze`. `fSample.fproj` ya no declara `cpu = max`.
  3. **Validación:** arnés de samples en verde (8/8 válidos, 30/30 negativos, 10/10 imágenes byte a byte) y arranques reales en QEMU con `-cpu max` (`A` y `hola` por COM1) tras el renombrado y la retirada.
* **Consecuencias:** el lenguaje deja de exigir declaraciones de CPU en cada `.fproj` y la superficie de `bitExtract` queda alineada con la terminología arquitectónica; la portabilidad por arquitectura se pospone al descriptor por target de la Fase 3 (Decisión 0024), que será quien rechace verbos intrínsecos en arquitecturas sin la capacidad. El detalle ejecutable vive en `FLUENT_SYNTAX_X64.md` §5.3 y §5.6.

### Decisión 0040 — Commit estable de IntelliSense en el IDE (2026-12-24)

* **Contexto:** el overlay de IntelliSense podía mostrar opciones válidas y rechazar el commit al comparar contadores internos de versión del documento contra la sesión publicada. RichEditBox también dispara `SelectionChanged` al restaurar el resaltado, undo/redo o una asistencia contextual; ese movimiento programático podía cerrar la sesión antes de Enter/click. Los contadores no describen el contenido actual y no deben decidir si una opción sigue vigente.
* **Decisión:**
  1. **Identidad de sesión por contenido y caret:** una sesión de IntelliSense queda vigente solo si su texto publicado coincide con el texto normalizado actual y el caret publicado coincide con el caret actual. Los contadores de solicitud/versión siguen usándose solo para cancelar peticiones en vuelo y publicar resultados vigentes; no participan en el commit.
  2. **Movimiento programático no cierra IntelliSense:** el manejo de `SelectionChanged` omite el cierre cuando se está aplicando resaltado, undo/redo, una asistencia contextual o un commit. Solo un movimiento real del caret/selección del usuario invalida la sesión.
  3. **Commit evaluado en una frontera pura:** `CompletionCommitEvaluator` dentro de `FluentASM_IDE` valida sesión, rango, ancho del caret, formato y texto de inserción sin depender de WinUI ni de `FluentASM_IDE.Common`. `CodeEditorControl` aplica únicamente el resultado aceptado y conserva el undo/rango/caret del editor.
  4. **Rechazos visibles:** cada rechazo termina con mensaje breve en la barra de estado e incidencia estructurada con caret, rango y longitud del texto. Nunca se falla silenciosamente por sesión obsoleta, rango inválido o caret fuera del rango.
  5. **Fallback del overlay:** al confirmar sin selección válida, el overlay puede seleccionar el primer ítem visible y aplicar la opción; no se acepta un ítem sin texto de inserción.
* **Consecuencias:** Enter/click de IntelliSense dejan de depender de contadores frágiles y los fallos restantes quedan reproducibles por estado. La corrección vive solo en `src/FluentASM_IDE`; no modifica `FluentASM_IDE.Common`, `FluentASM.Lsp` ni los workflows de release.

### Decisión 0041 — Disparadores de IntelliSense declarados por el LSP (2026-12-24)

* **Contexto:** el issue #75 detectó que el editor mantenía una lista local de caracteres de sintaxis (`.`, `@`, `[`) y no sabía que `<` también abre completado. Esa duplicación rompe la dirección de arquitectura `Core → Lsp → IDE`: cada carácter nuevo exigiría modificar la UI aunque el LSP ya conozca el contexto.
* **Decisión:**
  1. **Capacidad explícita:** `ILanguageService.GetCapabilities()` expone `LanguageCapabilities.CompletionTriggerCharacters`. `FluentLanguageServer` declara `.`, `@`, `[`, `<` como disparadores canónicos, y no introduce una segunda gramática en `FluentASM_IDE`.
  2. **Consumo en el editor:** `CodeEditorControl.ShouldTriggerAutomaticCompletion` consume la capacidad del LSP para el carácter inmediato y para el prefijo coalescido. La heurística local de dos letras conserva su papel como política de edición (no como conocimiento de sintaxis).
  3. **Sin cambios en Core:** esta decisión no altera lexer, parser, verbos, gramática ni `LanguageCatalog`; solo comunica la lista de caracteres que el cliente ya puede enviar al completado existente.
  4. **Validación:** el smoke test manual escribe `dt.define<` y verifica que el completado ofrece las magnitudes; Ctrl+Space conserva el disparador explícito, así como `.`, `@` y `[`.
* **Consecuencias:** el IDE deja de conocer caracteres específicos del lenguaje y nuevos disparadores se incorporan solo en el LSP. El contrato puede crecer hacia JSON-RPC en Fase 3 sin cambiar el modelo de edición. El detalle ejecutable vive en `ILanguageService`, `FluentLanguageServer` y `CodeEditorControl.ShouldTriggerAutomaticCompletion`.

### Decisión 0042 — `test` explícito sobre `frf`, máscaras e inmediatos x64 (2026-12-24)

* **Contexto:** el issue #81 identificó que `gprN.test(...)` presentaba falsamente al GPR como destino, ocultaba los efectos de `TEST` sobre `ZF`/`PF`/`CF`/`OF` y no expresaba las formas inmediatas con máscara sin introducir literales duros.
* **Decisión:**
  1. **Receptor físico honesto:** el único receptor válido de `test` es `(frf.zero; frf.parity; frf.carry(0); frf.overflow(0))`; no se aceptan tuplas parciales ni reordenadas. `gprN.test(...)` se retira con `FASM3012`.
  2. **Formas de operandos:** `test(gprN[:ancho])` realiza auto-prueba; `test(value gpr mask gpr)` exige anchos idénticos (`FASM3022`); `mask bit:N` expresa un único bit inmediato. `value` y `mask` son palabras contextuales dentro de esta llamada, no palabras globalmente reservadas.
  3. **Semántica Tipo 1:** los registros se leen, deben estar cargados (`FASM5006`) y no invalidarse tras `flowCall` (`FASM5003`); ningún GPR se modifica. `ZF`/`PF` quedan calculadas, `CF`/`OF` definidas en cero y `AF` indefinida (`FASM4012` si se lee después).
  4. **Codificación x64:** registros usan `84/85 /r`; inmediatos usan `A8/A9` para acumuladores y `F6/F7 /0` para los demás, seleccionando la forma más corta. Para 64 bits, `bit:0..30` puede usar `REX.W`; `bit:31` se emite como prueba equivalente de 32 bits sin `REX.W`, y `bit:32..63` se rechaza (`FASM3024`). Mezclar `:8..15` con cualquier requisito de REX emite `FASM3002`.
  5. **Herramientas:** Core es la fuente de verdad del verbo/metadatos; LSP completa la forma contextual, expone Quick Info y ofrece migración en `FASM3012`. `FluentASM.Sample` valida bytes exactos y negativos sin crear un proyecto `*Tests.csproj`; la salida representativa se contrastó con NASM. La lectura directa de `.data` como máscara queda fuera de esta etapa.
* **Consecuencias:** `test` no puede confundirse con una operación que escribe un GPR; el salto posterior puede nombrar directamente la bandera que consulta. La sintaxis legacy debe migrarse a la tupla canónica; para máscaras multi-bit se carga un registro auxiliar. La especificación detallada vive en `proposal-0040-test-explicito.md`, `FLUENT_SYNTAX.md` §7/§8/§10 y `FLUENT_SYNTAX_X64.md` §5.3/§7/§8.

### Decisión 0043 — Comando contextual para generar una rutina desde una referencia faltante (2026-12-24)

* **Contexto:** el issue #82 pide generar el esqueleto de una rutina referenciada por `ipr.flowCall(...)` pero aún no declarada (`FASM5001`). La propuesta inicial combinaba un botón Quick Fix del diagnóstico con un comando de paleta; tras revisar el diseño se prefiere una única superficie ligada al contexto del cursor.
* **Decisión:**
  1. **Principio de superficies:** la generación estructural cuyo destino depende del caret es un **comando contextual de paleta**; los Quick Fixes siguen reservados a correcciones locales ligadas a un diagnóstico. `FASM5001` conserva su diagnóstico y **no** ofrece botón Quick Fix.
  2. **Nombre y visibilidad:** `/generate-routine-from-reference` solo aparece cuando el caret está dentro del identificador `target` de una referencia de rutina no resuelta y generable; desaparece al mover el cursor fuera, al resolverse el símbolo o al dejar de ser válido el contrato. El chequeo se repite al ejecutar y nunca se aplica una edición obtenida de un snapshot anterior.
  3. **Referencias cubiertas y fuente única:** `FlowContracts` en `FluentASM.Core` lee `ipr.flowCall(c -> c.target(...).inputs(...).output(...))` en forma larga y `ipr.flowCall(rutina)` en forma corta. El LSP resuelve la posición sobre el AST/snapshot, verifica `FASM5001`, ausencia del símbolo y validez de la firma; la IDE solo presenta y aplica el comando calculado por `ILanguageService.GetContextualCommands(uri, position)`.
  4. **Esqueleto seguro:** se inserta al final del bloque `ex.routines(<id> -> { ... })` (no en la forma anónima `_ -> { ... }`). Entradas posicionales `argK<byte:N>` sobre la ABI `gpr1`/`gpr2`/`gpr8`/`gpr9` y anchos `byte:1/2/4/8`; con `.output(...)`, `d.returns(...)` y `<referencia>.copy(defaultValue)` como inicialización segura; siempre cierra con `ipr.flowStackJump()`. No se inventan algoritmos, puertos, datos ni registros de trabajo, y no se usa marcador `$0` porque `LspTextEdit` no tiene contrato de snippets.
  5. **Casos no generables:** rutina existente, contrato malformado, más de cuatro entradas, entradas no canónicas, salida inválida o bloque de rutinas anónimo. En esos casos no se muestra el comando; los diagnósticos de contrato existentes siguen guiando la corrección manual.
  6. **Retroalimentación:** sin contexto válido al ejecutar, el `StatusDock` informa que hay que situar el cursor sobre el nombre de una rutina faltante (Decisión 0029); la substitución se aplica como una sola operación de deshacer.
* **Consecuencias:** la intención de generación queda ligada al símbolo bajo el cursor, se elimina la ambigüedad de varias llamadas o targets faltantes y se preserva el API de Quick Fixes sin mezclar ambas semánticas. Si futuras sintaxis introducen nuevas referencias a rutinas, se amplía el resolver del LSP y el mismo comando las reutiliza sin duplicar conocimiento en la IDE. El detalle ejecutable vive en `plan-0016-generar-rutina-faltante-flowcall.md`.

### Decisión 0044 — Comentar y descomentar líneas desde la paleta (2026-12-24)

* **Contexto:** el issue #83 pide comentar o descomentar la línea del caret o un bloque seleccionado sin reescribir manualmente cada línea. El comentario canónico de Fase 1 es `//` y la operación es puramente editorial: no necesita cambiar el servidor de lenguaje ni la gramática.
* **Decisión:**
  1. **Comando y atajo:** `/toggle-comment` con contexto `Document` y atajo `Ctrl+K, Ctrl+C` (no compite con `Ctrl+/` de la paleta ni con `Ctrl+K, Ctrl+D` del formateo).
  2. **Regla de alternancia:** sin selección se actúa sobre la línea completa del caret; con selección, sobre todas las líneas completas afectadas (excluyendo la línea siguiente si el rango termina justo en su inicio). Si todas las líneas no vacías están comentadas, se quita un único prefijo `//` y un espacio inmediatamente posterior si existe; si alguna no lo está, se antepone `// ` a todas las líneas no vacías, preservando la sangría.
  3. **Líneas vacías:** las líneas vacías o con solo espacios/tab no se modifican ni cuentan para decidir el sentido de la alternancia.
  4. **Aplicación:** `LineCommentToggle` (Capa A, sin cambios en LSP/Core) calcula ediciones mínimas y el rango coherente de caret/selección resultante; `CodeEditorControl` las aplica con `TextEditApplier` y `ApplyFormattingResult` como un único paso forzado de deshacer, conservando selección, historial y revalidación.
* **Consecuencias:** el editor ofrece la operación estándar sin acoplar Core ni LSP a una acción de interfaz, y el formato `// ` permite ida y vuelta exacta con `// código` sin desplazar la sangría. No se añaden comentarios de bloque ni sintaxis nueva.

### Decisión 0045 — Snippets contextuales de instrucciones complejas desde el LSP (2026-12-24)

* **Contexto:** el issue #84 señala que las formas multinomio (`flowLoop`, `test`, `flowCall`, `bitExtract`, `port.outputIO`/`port.inputIO`) obligan a recordar y escribir manualmente toda la gramática cuando el completado solo ofrece el nombre del verbo o un argumento.
* **Decisión:**
  1. **Fuente única de plantillas:** `LanguageCatalog.Snippets` expone las plantillas canónicas con marcadores `$0` y `${n:predeterminado}`; `FluentASM.Lsp.ContextualCompletionProvider` las adapta al contexto y construye los `LspCompletionItem` con `InsertTextFormat.Snippet` y caret en el primer marcador editable (`$1`). La IDE no define plantillas propias.
  2. **Adaptación contextual:** los snippets se filtran y rellenan con tipos conocidos del documento: etiquetas locales previas (`flowLoop`), rutinas existentes con sus `.inputs(...)`/`.output(...)` reales (`flowCall`), GPR cargados y anchos compatibles (`test`, `bitExtract`) y direcciones/acumuladores válidos (`port.outputIO`/`port.inputIO`). No se ofrece texto libre para un destino de `flowCall` ausente: la generación de la rutina faltante permanece en `/generate-routine-from-reference` (Decisión 0043).
  3. **Quick Info conservado:** cada snippet hereda los metadatos del verbo del catálogo, por lo que la tarjeta de IntelliSense (Decisión 0033) sigue mostrando firma, entradas y banderas.
  4. **Resolución en la IDE:** `SnippetTemplate` retira los marcadores antes de insertar, coloca el caret en `$1` y selecciona su texto predeterminado para sustituirlo al escribir; `$0` marca el punto final cuando no hay `$1`. `CompletionCommitEvaluator` y `CodeEditorControl` comparten esta resolución, ignorando el `$0` literal que se insertaba antes.
* **Consecuencias:** las formas canónicas más complejas se insertan con un solo gesto y el cursor queda en el primer dato que el usuario debe elegir, sin duplicar gramática en la IDE ni introducir cambios de sintaxis.

### Decisión 0046 — `compare` explícito sobre `frf` con `compare(op1 with op2)` (2026-12-25)

* **Contexto:** el issue #93 identificó que `gpr1.compare(gpr2)` presentaba falsamente al GPR como destino cuando `CMP` no escribe ningún registro: lo único que muta en la CPU es `frf`. Además ocultaba el orden asimétrico de la resta (`op1 - op2`) y el contrato de banderas, que a diferencia de `test` define también `AF`.
* **Decisión:**
  1. **Receptor físico honesto:** el único receptor válido de `compare` es la tupla exacta `(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)` (sin subconjuntos ni reorden); `gprN.compare(...)` se retira con `FASM3012` y Quick Fix de migración en el LSP.
  2. **Orden explícito con palabra contextual:** la forma canónica es `compare(op1 with op2)`; `with` es palabra contextual válida solo dentro de `compare(...)` (sigue siendo un identificador de usuario válido fuera) y fija que la resta física es `op1 - op2`, de modo que `frf.below` equivale a `op1 < op2`. Las comas quedan reservadas a listas homogéneas.
  3. **Semántica Tipo 1:** ambos operandos son `gpr` de solo lectura, del mismo ancho (`FASM3022`), sin mezcla `:8..15` + `REX` (`FASM3002`), cargados (`FASM5006`) y no invalidados tras `flowCall` (`FASM5003`); ningún GPR se marca como modificado. `compare` define las cinco banderas expuestas (`ZF`, `CF`, `OF`, `PF`, `AF`), el contraste físico con `test` (que deja `AF` indefinida y fuerza `CF`/`OF` a cero) queda visible desde la propia tupla.
  4. **Codificación x64 determinista:** siempre `CMP r/m, r` con `op1` en `ModRM.rm` y `op2` en `ModRM.reg`: `38 /r` (8 bits), `66 39 /r` (16 bits), `39 /r` (32 bits) y `48 39 /r` (64 bits), con `REX` cuando el operando lo exige.
  5. **Límites mantenidos:** sin auto-comparación (`test(gprN)` sigue siendo la forma canónica para comprobar cero), sin inmediatos ni `defaultValue` ni `bit:N`, sin lectura directa de `.data` y sin comparaciones con signo (`frf.sign` no expuesta en Fase 1). No se aceptan tuplas parciales (`FASM4001`).
  6. **Herramientas:** Core es la fuente de verdad (catálogo, snippet `(frf...).compare(${1:gpr1} with ${2:gpr2})`, palabra contextual `with`); el LSP ofrece snippet adaptado a registros cargados, completado paso a paso (`op1` → `with` → `op2` filtrado por ancho compatible), Quick Info de `compare` y `with`, y Quick Fix de migración. `FluentASM_IDE` consume todo sin lógica propia; `FluentASM.Sample` valida bytes exactos y negativos (`--test-0043`).
* **Consecuencias:** `compare` no puede confundirse con una operación que escribe un GPR y el salto posterior nombra directamente la bandera consultada con el orden de lectura natural. La especificación detallada vive en `proposal-0043-compare.md`, `FLUENT_SYNTAX.md` §5.3/§7/§8/§10 y `FLUENT_SYNTAX_X64.md` §5.2/§7.2/§8.

### Decisión 0047 — Evolución física y unificada de `add` (`ADD` y `ADC`) (2026-12-25)

* **Contexto:** el issue #96 identificó que `gpr0.add(gpr1)` ocultaba la mutación de las cinco banderas de `frf` y que `addWithCarry(gpr1)` leía `frf.carry` sin nombrarlo y duplicaba el verbo para una misma familia aritmética; además `add(bit:N)` estaba acotado a `1..127` en 64 bits, no se protegía `gpr4` (`Stack`/`RSP`) frente a porciones `:32`/`:16`/`:8` ni se registraba que `Stack.reserve`/`Stack.release` mutan `frf`.
* **Decisión:**
  1. **Un solo verbo `add` con receptor físico honesto:** `(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 [plus frf.carry])`. Tupla exacta (sin subconjuntos ni reorden, `FASM4001`); `op1` debe coincidir con `dst` en x64 (sin `MOV` oculto). `gprN.add(...)` y `gprN.addWithCarry(...)` se retiran con `FASM3012` y Quick Fix de migración en el LSP.
  2. **Palabra contextual `plus`:** separa los operandos y fija su orden; `plus frf.carry` en posición final selecciona `ADC` y exige `frf.carry` definida (`FASM4012`). Fuera de `add(...)` sigue siendo un identificador de usuario válido. `defaultValue` solo es válido en `ADC` (`ADC r, 0`, `83 /2 00`); en `ADD` se rechaza (`FASM4001`/`FASM3024`).
  3. **Anchos e inmediatos completos:** segundo operando `gpr[:ancho]` del mismo ancho (`FASM3022`), `bit:N` o `símbolo.value.length` (capacidad declarada en bytes); `byte:N` se rechaza (`FASM3020`). Límites físicos: `1..255` en `:8`, `1..65_535` en `:16`, `1..4_294_967_295` en `:32`, `1..2_147_483_647` en `:64` (extensión de signo del `imm32`; `0` solo en `ADC`, fuera de rango `FASM3024`).
  4. **MSB y protección de `Stack`:** `:32` pone a cero los bits `32..63` del registro físico; `:16`/`:8`/`:8..15` preservan los bits superiores. `gpr4` y sus porciones no se admiten en `add` (`FASM4001`); `Stack.reserve`/`Stack.release` (`SUB`/`ADD RSP, imm`) mutan `frf` y dejan las banderas aritméticas indefinidas en el analizador Tipo 1, de modo que un salto o `plus frf.carry` posterior sin nueva definición emite `FASM4012`.
  5. **Codificación x64 determinista:** misma rutina parametrizada para `ADD` (`/0`, bases `0x00`/`0x04`) y `ADC` (`/2`, bases `0x10`/`0x14`), siempre en la forma más corta: `00`/`01`/`66 01`/`48 01` (`+0x10` en `ADC`), `04`/`14`, `05`/`15`, `80 /0,/2 ib`, `83 /0,/2 ib`, `81 /0,/2 id` con `REX` cuando corresponde. Los bytes de las sumas previas de 64 bits no cambian.
  6. **Herramientas y migración:** Core expone el catálogo, `plus`, los snippets `add` y `addWithCarry` y la presentación de `add`; el LSP ofrece snippets adaptados, completado paso a paso (`dst` → `plus` → `op2` → `plus frf.carry`), Quick Info y Quick Fixes `FASM3012`. `FluentASM_IDE` consume todo sin lógica propia. Los proyectos, muestras y plantillas se migran en el mismo cambio; `FluentASM.Sample` valida `addExplicito.fasm` byte a byte contra NASM, `addDemo.fasm` en ejecución real y la suite `--test-0046`.
* **Consecuencias:** el receptor nombra todo lo que muta la CPU y la lectura de `frf.carry` deja de ser implícita; `add` cubre todos los anchos físicos y la suma multiprecisión de 128 bits sin añadir verbos ni códigos de diagnóstico redundantes. La especificación detallada vive en `proposal-0046-evolucion-add.md`, `FLUENT_SYNTAX.md` §3.4/§5.1/§7/§8/§10 y `FLUENT_SYNTAX_X64.md` §5.2/§5.4/§7/§8.

### Decisión 0048 — Sistema de documentación v1 (`.fdoc.json`) multilingüe resuelto por clave canónica en el LSP (2026-12-29)

* **Contexto:** el issue #99 plantea que `LanguageCatalog` en `FluentASM.Core` es la verdad del lenguaje (verbos, registros, puertos, banderas y `DiagnosticIds`), pero no dispone de una fuente de documentación editable, *diffable* en Git y multilingüe alineada con `Core → Lsp → IDE`, y la Decisión 0033 exige Quick Info y Hover sin campos de relleno. Las anclas en el código `.fasm` (comentarios tipo `// codeDoc1`) son frágiles y acoplan la documentación a la ubicación del texto, mientras que el binario indexado `fasm.fdoc` pertenece a Fase 4.
* **Decisión:**
  1. **Fuente JSON v1:** `src/FluentASM.Lsp/Docs/fasm.es.fdoc.json` y `fasm.en.fdoc.json` (con `fasm.fdoc.schema.json`, `schemaVersion: 1`, `locale`, `fallbackLocale` y `entries`) son la fuente editable de la documentación; no se parsea JSON en cada petición del editor.
  2. **Carga única e índice:** `FluentASM.Lsp/Docs/FdocCatalog.cs` carga al iniciar `ILanguageService` el archivo del idioma activo y el de respaldo en `Dictionary<string, FdocEntry>` (`O(1)` por clave canónica). Los archivos se incrustan como recursos del ensamblado y se copian a la salida; admiten sobreescritura desde un directorio externo.
  3. **Sin anclas frágiles:** los símbolos del lenguaje no llevan comentarios de documentación en `.fasm`; toda la documentación se resuelve por clave canónica independiente del idioma con los prefijos `verb.`, `reg.`, `unit.`, `flag.`, `port.` y `diag.`. `FdocKeys` proyecta los ítems de `LspCatalog` a esas claves y `ValidateAgainstCatalog()` comprueba las claves contra `LanguageCatalog`.
  4. **Idioma según el OS y *fallback*:** `CultureInfo.CurrentUICulture.TwoLetterISOLanguageName` selecciona `es` o `en` (cualquier otro idioma cae a `en`). Si falta una clave concreta en el idioma activo, se resuelve clave por clave desde el `fallbackLocale` declarado por el propio JSON.
  5. **Presentación sin relleno:** el formateo de `summary`, `physics`, `syntax`, `examples` y `seeAlso` omite los campos vacíos (Decisión 0033) y usa las etiquetas del idioma de la entrada resuelta. `FluentLanguageServer` sirve esas descripciones en `hover`, `completion` y Quick Info (`Detail`/`Metadata.Description`), conservando los metadatos de `Core` para los símbolos sin entrada fdoc.
  6. **Separación de capas:** `FluentASM.Core` sigue siendo la única verdad del lenguaje y no almacena traducciones; `FluentASM.Lsp` posee la documentación y el índice; `FluentASM_IDE` no lee `.fdoc.json` ni contiene textos del lenguaje y solo renderiza lo que entrega `ILanguageService`.
  7. **Evolución a Fase 4:** el mismo esquema servirá de entrada al compilador del binario indexado `fasm.fdoc` (cabecera + tabla de strings/offsets + índice por idioma), validando las claves contra `LanguageCatalog`.
* **Consecuencias:** la documentación pasa a ser legible, *diffable* y traducible en Git sin tocar el código `.fasm`, con resolución en `O(1)` y sin coste de parseo por petición. Se acepta mantener sincronizadas las dos locales (paridad de claves verificable) y un respaldo en `Core` para símbolos aún no documentados; la compilación a `fasm.fdoc` queda diferida a Fase 4. El detalle ejecutable vive en `src/FluentASM.Lsp/Docs/` y en `proposal-documentation-v1-fdoc-json.md`.

### Decisión 0049 — Ícono, color y dimensiones de IntelliSense desde `fdoc.json` con sobrescritura explícita del IDE (2026-12-31)

* **Contexto:** la asociación `Categoría → Ícono` y `Categoría → Color` estaba duplicada y hardcodeada en el IDE (`CompletionCategory.IconFor` / `BrushForCategory` en `CompletionCategory.cs` y un segundo `switch` de `colorKey` en `CompletionItem.FromLsp`). El LSP envía categorías (`LspCompletionItem.Category`, `FluentItemMetadata.Category`, `FdocCard.Category`), pero el IDE solo reconocía un subconjunto (`Rutinas`, `Etiquetas`, `Snippets`, `Parámetros`, `Todos`, `Methods` caían en `FluentIconKind.Code` + `CategoryVerbBrush`). Cada categoría nueva del LSP exigía editar dos `switch` del IDE. La Decisión 0048 ya estableció `fdoc.json` como fuente de documentación; es coherente que el equipo de documentación también asigne ahí el ícono, el color y las dimensiones de cada símbolo, con un único lugar de normalización.

* **Decisión:**
  1. **`fdoc.json` es la fuente de verdad visual:** cada entrada canónica en `fasm.es.fdoc.json` / `fasm.en.fdoc.json` puede declarar un bloque opcional `visual` con `iconId` (nombre oficial `ic_fluent_*_20_regular` del commit fijado `a3de632…`), `colorKey` (clave de recurso de tema de `App.xaml`, **nunca un hexadecimal literal**), `recommendedSizeDip`, `minSizeDip` y `maxSizeDip` (para SVG/PathIcon bastan mínima y recomendada). `visual` no varía por idioma y se valida idéntico entre `es` y `en`.
  2. **Esquema:** `fasm.fdoc.schema.json` define el objeto opcional `visual` (`iconId` obligatorio si existe `visual`, `colorKey` con patrón de clave de recurso, tamaños numéricos positivos). `ValidateAgainstCatalog()` comprueba que los `iconId` existan en `FluentIconKind`, que los `colorKey` existan en los `ThemeDictionaries` de `App.xaml`, y que el `visual` sea idéntico entre locales.
  3. **El LSP solo reenvía:** `LspIconVisual` (`IconId`, `ColorKey`, `SizeDip`, `MinSizeDip`, `MaxSizeDip`, `RecommendedSizeDip`) se añade como campo opcional a `LspCompletionItem` y `FdocCard` en `FluentASM.Lsp.Protocol`. `FluentLanguageServer` lo propaga desde `FdocEntry.Visual` en `ApplyFdoc` / `LocalizeCompletions`; `Catalog/LspCatalog.cs` deja de ser la fuente de ícono/color.
  4. **El IDE consume y solo sobrescribe explícitamente:** `IntelliSenseVisualPolicy` (nuevo en `FluentASM_IDE.Helpers`) resuelve ícono, color y tamaño con esta precedencia: (1) sobrescritura **explícita** del IDE declarada en `App.xaml` + `IntelliSenseVisualPolicy` (por defecto no existe ninguna asignación pre-escrita), (2) valor de `fdoc.json` propagado por el LSP, (3) fallback técnico del IDE (`Code`, `CategoryVerbBrush`, tamaño del slot). Se valida `ColorKey` contra `Application.Current.Resources` y el tamaño dentro de `minSizeDip`/`maxSizeDip`.
  5. **Migración y limpieza:** se eliminan `CompletionCategory.IconFor`, `BrushForCategory` y los `switch` de `colorKey` en `CompletionItem.FromLsp` una vez migrados todos los llamadores (`CompletionItem`, `HoverService`, chips de `IntelliSenseOverlay`). Lo que no se use se quita para no generar suciedad.
  6. **Catálogo y dimensiones:** `FluentIconCatalog.TryParse(string iconId, out FluentIconKind kind)` resuelve O(1) el nombre oficial a `FluentIconKind` desde el catálogo de 2841 iconos. `FluentIconView.Size` (`DependencyProperty` en DIP) escala el trazo SVG oficial sobre la retícula 20 × 20.
  7. **Documentación visual:** `rsc/icon-for-ide.html` se regenera para reflejar que el origen de ícono/color/tamaño es `fdoc.json` + política de sobrescritura del IDE.
  8. **Estandarización de ficheros `.fdoc.json` (ver abajo):** ubicación, claves canónicas, campos de documentación y de `visual`, reglas de iconos/colores/dimensiones, paridad y *fallback* entre locales, manual de identidad del IDE y validación local.

* **Estandarización de ficheros de documentación (`.fdoc.json`):**
  1. **Ubicación y nombres:** `src/FluentASM.Lsp/Docs/fasm.es.fdoc.json`, `fasm.en.fdoc.json` y `fasm.fdoc.schema.json`; `schemaVersion: 1`, `locale`, `fallbackLocale`, `entries`. Carga única en `FdocCatalog`.
  2. **Claves canónicas:** prefijos `verb.`, `reg.`, `unit.`, `flag.`, `port.`, `diag.`; una clave por símbolo independiente del idioma; validación contra `LanguageCatalog` mediante `FdocKeys` / `ValidateAgainstCatalog()`.
  3. **Campos de documentación:** `category`, `summary`, `physics`, `syntax`, `examples`, `seeAlso`, con omisión de campos vacíos (Decisión 0033) y etiquetas de sección localizadas.
  4. **Campos de `visual`:**
     - `iconId`: nombre oficial `ic_fluent_*_20_regular` del commit fijado `a3de63245b4fa49c30e20d9838593a105affe774` (Decisión 0016: trazos SVG oficiales, nunca fuentes `.ttf` ni puntos de código sueltos).
     - `colorKey`: clave de `App.xaml` (`Category*Brush`, `PrimaryBrush`, …); **prohibido cualquier hexadecimal literal**.
     - `recommendedSizeDip`, `minSizeDip`, `maxSizeDip`: DIP positivos; para SVG/PathIcon son suficientes mínima y recomendada; `maxSizeDip` es opcional.
     - `visual` es idéntico en todas las locales y no se traduce.
  5. **Paridad y *fallback*:** mismas claves en `es` y `en`; si falta una clave en el idioma activo se resuelve desde `fallbackLocale` clave por clave (Decisión 0048).
  6. **Manual de identidad del IDE:** los *overrides* de color y tamaño viven únicamente en `App.xaml` + `IntelliSenseVisualPolicy.cs` (C#); cualquier sobrescritura debe ser explícita y documentada en el código, no una tabla implícita por categoría.
  7. **Validación local:** `dotnet build src/FluentASM.slnx` (0 advertencias), `ValidateAgainstCatalog`, `pwsh -File src/FluentASM_IDE/Assets/Icons/verify-fluent-icons.ps1` y comprobación de esquema/paridad de `visual`, además de regenerar `rsc/icon-for-ide.html` si cambia el origen de íconos o colores.

* **Consecuencias:** una sola fuente de verdad mantenible por el equipo de documentación; las categorías nuevas del LSP (`Rutinas`, `Etiquetas`, `Snippets`, futuras) reciben ícono y color correctos añadiendo solo la entrada en `fdoc.json`, sin editar el IDE. El IDE respeta `iconId`, `colorKey` y dimensiones de `fdoc.json` salvo sobrescritura explícita declarada en `App.xaml` / `IntelliSenseVisualPolicy.cs`, y el cambio de tema claro/oscuro sigue funcionando. Coste de migración: ampliar el esquema v1, `FdocCatalog`, el protocolo y migrar los consumidores del IDE; se conserva el build Release con 0 advertencias/0 errores y `verify-fluent-icons.ps1` en 0 errores. El detalle ejecutable vive en `proposal-0049-icono-color-lsp-con-identidad-ide.md`.

## CI-CD (Integración y Despliegue Continuos)

GitHub Actions **no se ejecuta en cada Pull Request**: así no se consumen minutos de ejecución por cambios que aún están en revisión. La validación es local y obligatoria antes de abrir el PR:

1. `dotnet build src/FluentASM.slnx` sin advertencias (`.editorconfig` y `TreatWarningsAsErrors`).
2. `dotnet run --project src/FluentASM.Sample` con el `RESUMEN` final en orden; incluye la ejecución en memoria de M4 y, si QEMU está instalado, el arranque real de `serialBareMetal.img` (si no lo está, imprime la ruta y el comando sin fallar).
3. Si el cambio toca el codificador x64 o el layout de la imagen, contraste de bytes con NASM y prueba de la `.img` en QEMU. Además, `fluentasm build <ruta> --map` debe mostrar una entrada en el offset 0 y una suma de secciones igual al tamaño exacto del `.x64`, sin relleno oculto.
4. Si el cambio toca los iconos del IDE, `pwsh -File src/FluentASM_IDE/Assets/Icons/verify-fluent-icons.ps1` (contrasta el catálogo, el enum y el manifiesto de Fluent UI System Icons con los SVG oficiales del commit fijado; `-RefreshOfficial` vuelve a descargarlos).
5. Si el cambio toca F2B, abrir `src/fSample/fSample.fproj` y ejecutar `F5` o `/run`: la consola de QEMU debe mostrar `hola, mundo` por COM1 (el proyecto recorre cada bloque de 8 bytes del mensaje y corta en el NUL de relleno con la tupla explícita de `test` sobre `frf`, Decisión 0042; el `.fproj` no declara ninguna clave de CPU). Este proyecto es el banco manual; los `samples` de `FluentASM.Sample` siguen siendo el banco automático.
6. Si el cambio toca F2C, abrir `src/myCalculator/myCalculator.fworkspace`: el selector split debe avanzar y abrir la lista sin perder el foco, `Ctrl+/` debe abrir la paleta, `Ctrl+B` solo debe generar `src/myCalculator/myCalculator.x64` y `F5` debe producir la `.img` en la misma raíz y mostrar `82` por COM1.
7. Si el cambio toca F2D, ejecutar `fluentasm build src/myCalculator/myCalculator.fworkspace --map`: debe escribir solo `src/myCalculator/myCalculator.x64`, imprimir el mapa con `main`, `sumar` y `restar` y no crear artefactos en `src/core/`, `src/additionOperation/` ni `src/subtractionOperation/`. `FluentASM.Sample` ya valida esa coherencia en su sección F2D.
8. Si el cambio toca IntelliSense del IDE, smoke test manual: escribir ≥2 caracteres, usar los disparadores declarados por el LSP (`.`, `@`, `[`, `<`) o usar Ctrl+Space; escribir `dt.define<` debe abrir las magnitudes y seleccionar una opción debe insertarla como `dt.define<bit:N>`/`dt.define<byte:N>` según el contexto; presionar Enter o hacer click debe insertar la opción; mover el caret con el overlay abierto debe mostrar un rechazo visible en la barra de estado (nunca un fallo mudo). `dotnet build src/FluentASM.slnx -p:Platform=x64` debe conservar 0 errores y el contraste XAML WinUI debe conservarse.

La automatización solo actúa cuando un PR **ya está mergeado**:

| Flujo | Rama de destino | Resultado |
|---|---|---|
| `.github/workflows/dev-release.yml` | `develop` | Lee las líneas `ver(...)` del PR, aplica la versión, compila en Release y publica cada proyecto con versión como *prerelease* `x.x.x-preview`. Si la versión no es mayor que la última *prerelease*, no publica. |
| `.github/workflows/prod-release.yml` | `main` | El mismo proceso con las líneas `ver(...)` del PR de promoción, publicando las versiones estables `x.x.x` (sin `-preview`). Si la versión no es mayor que la última estable, no publica. |

Ningún flujo modifica el repositorio: la versión aplicada vive solo en el runner que genera los ZIP. Un `skip` deja el job en verde con el motivo en el registro; solo un error real (versión mal escrita, fallo de compilación o de publicación) marca el job como fallido.

## Reportar errores

Si encuentras un error, abre un issue con la siguiente información:
1. Qué esperabas que pasara.
2. Qué pasó en realidad.
3. El código que usaste (fragmento de FluentASM y su `.fproj` si aplica).
4. Tu versión del SDK de .NET.

## Licencia

Al contribuir, aceptas que tus contribuciones se liberen bajo la misma licencia del proyecto.
