# Referencia de sintaxis de FluentASM (Común)

> **Documento compartido.** Define la sintaxis, el modelo de tipos físicos, las reglas de flujo *type-state*, los contratos y los verbos comunes a **todas** las arquitecturas soportadas por FluentASM.
> Los registros físicos concretos, modos de direccionamiento propios y codificación a bytes de cada procesador se definen en su documento específico (para x64, véase [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md)).

## 1. Propósito de la capa común

FluentASM separa lo que es **universal en la programación de máquinas** (cómo se estructura un programa, cómo se miden bits y bytes, cómo fluyen los datos, cómo se definen contratos entre rutinas y cómo se garantiza la Seguridad Tipo 1) de lo que pertenece a **una CPU concreta** (cuántos registros físicos tiene, cómo se llaman, qué instrucciones exclusivas posee, cómo codifica y qué convención de llamada usa).

Todo lo definido en este documento busca que un programa que utilice únicamente construcciones comunes produzca el **mismo resultado observable** sin importar la arquitectura destino, verificándose mediante pruebas equivalentes cuando se incorporen nuevas arquitecturas (Fase 3).

La frontera es deliberada:

- **Núcleo común (este documento):** estructura `Proyecto.data(...).execute(...).initialize()`, modelo `bit`/`byte`, datos y `defaultValue`, contratos de llamada, reglas de flujo, verbos comunes y diagnósticos portables.
- **Documento de arquitectura (por ejemplo, [`FLUENT_SYNTAX_X64.md`](FLUENT_SYNTAX_X64.md)):** registros físicos, porciones, anchos reales, direccionamiento, banderas, endianness, alineación, convención de llamada, codificación y catálogo mínimo.
- **Intrínsecos de target:** instrucciones o recursos que solo existen en una CPU. Se documentan en su arquitectura, son explícitos y el compilador los rechaza cuando el target no los soporta. No cambian la sintaxis común ni se traducen en silencio a otra cosa.

## 2. Proyecto y estructura de un archivo `sourcesCode.fasm`

### 2.1 Vínculo con `.fproj`

En Fase 1, cada proyecto vive en su propio directorio (`src/<nombreProyecto>/`) con dos archivos principales:

- `<nombreProyecto>.fproj`: configuración del proyecto en texto simple legible (nombre del proyecto, arquitectura objetivo, archivos fuente, punto de entrada).
- `sourcesCode.fasm`: código fuente cuyo identificador raíz **debe coincidir** con el nombre declarado en el `.fproj`.

El `.fproj` **no declara características de CPU**: el compilador asume siempre el nivel de características más completo (ISA completa, equivalente a QEMU `-cpu max`), que es el entorno de ejecución estandarizado del proyecto. Las claves `cpu` y `features` de la Decisión 0037 se retiraron en la Decisión 0039 (junto con los diagnósticos `FASM2022` y `FASM4027`); escribirlas produce "Clave desconocida". Ver [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md) §5.3.

No se repite una palabra clave genérica `program`: el proyecto ya fue nombrado en `.fproj`.

### 2.2 Flujo *Type-State* de nivel superior

El archivo sigue un flujo guiado por contexto (*type-state*):

```text
NombreDelProyecto  →  [ .data(...) ]  →  .execute(...)  →  .initialize()
```

- **`.data(dt -> { ... })` *(opcional)*:** Declara espacios de datos, valores iniciales o recursos externos. Si se omite, el programa no genera sección de datos propia.
- **`.execute(ex -> { ... })` *(obligatoria)*:** Contiene las rutinas ejecutables del programa.
- **`.initialize()` *(terminal obligatorio)*:** Cierra el contrato del programa e indica al compilador que la estructura está completa. Después de `.initialize()` no es válido encadenar más secciones.

Bajo el **Principio de Garantía de Completitud**, todo campo de configuración no especificado explícitamente (como tamaño de pila inicial o plantilla por defecto de la arquitectura activa) toma los valores predeterminados documentados del proyecto en `.fproj`, conocidos tanto por el programador como por el compilador.

### 2.3 Ejemplo completo (ilustrado sobre x64)

*(Los nombres `gpr0`, `gpr1`, `gpr2` corresponden al archivo de registros nativo de x64 definido en [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md)).*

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

## 3. Reglas léxicas y sintácticas

### 3.1 Convenciones de escritura y sensibilidad a mayúsculas

El lenguaje es **estrictamente sensible a mayúsculas y minúsculas**.

| Elemento | Convención | Ejemplos |
|---|---|---|
| Registros de propósito general | `gpr` + índice, camelCase | `gpr0`–`gpr15` (nunca `GprN`) |
| Unidades de estado (`ipr`, `frf`) | minúsculas | `ipr`, `frf` (nunca `Ipr`, `Frf`) |
| Otras unidades físicas | minúsculas (salvo `Stack`) | `cpu`, `port.com1`, `port.com2`, `Stack` |
| Magnitudes físicas | minúsculas | `bit`, `byte`, `kiloByte` (nunca `Bit`, `Byte`, `KiloByte`) |
| Verbos, miembros y porciones | `camelCase` y operador `:` | `copy`, `add`, `flowCall`, `símbolo.value`, `símbolo.value.length`, `gpr0:32`, `gpr0:8..15` |
| Identificadores de usuario | `camelCase` | `miCalculadoraCli`, `numA`, `sumar` |
| Etiquetas locales | `@` + `camelCase` | `@bucle`, `@fin` |
| Comentarios | `//` o `/* ... */` | `// nota de línea`, `/* bloque */` |

> `GprN`, `Ipr`, `Frf` y los nombres históricos (`Rax`, `Eax`, etc.) no son canónicos: el compilador los diagnostica (`FASM3012`) y sugiere `ipr`, `frf`, `gprN` y la porción `:` equivalente. Las porciones de `gprN` se escriben siempre con `:` (`gpr0:32`), no con `.low32`.

### 3.2 Literales numéricos estructurales y de datos

| Tipo | Sintaxis | Ejemplos |
|---|---|---|
| Decimal | dígitos (con `_` opcional) | `8`, `64`, `1_024` |
| Hexadecimal | `0x` + dígitos hex | `0x10`, `0x03F8`, `0xFF` |
| Binario | `0b` + bits | `0b1010_0101` |
| Negativo | `-` + entero (solo offsets de dirección) | `-16` |
| Cadena | comillas dobles con escapes (solo en `.data`) | `"Hola\n"` |

Escapes válidos en cadenas de `.data`: `\n`, `\t`, `\r`, `\0`, `\\`, `\"`, `\xNN`.
No existen literales de coma flotante ni de carácter aislado en instrucciones.

### 3.3 Puntuación y desambiguación

| Símbolo / Forma | Regla | Ejemplo |
|---|---|---|
| **`()`** | Realmente vacío (sin parámetros ni argumentos) | `d.run(() -> { ... })`, `ipr.flowStackJump()` |
| **`(_)` o `_`** | Implícito por plantilla (elemento único o configuración por defecto) | `.routines(_ -> { ... })` |
| **`(x, y)`** | Lista homogénea del mismo tipo y en orden | `.inputs(gpr1, gpr2)`, `(arg1<byte:8>, arg2<byte:8>)` |
| **`(x;y)`** | Par ordenado `(alto;bajo)` para `multiply`/`divide`, o tupla de efectos para `flowLoop` | `(gpr2;gpr0).multiply(gpr3)`, `(ipr; gpr1.decrement).flowLoop(@lbl)` |
| **`.`** | Navegación *type-state*, acceso a miembro/bandera, miembro de `.data` o invocación de acción | `frf.zero`, `ipr.current`, `gpr0.copy(...)`, `numA.value`, `numA.value.length`, `numA.address` |
| **`:`** | Porción de `gprN`, posición/porción de un símbolo de `.data` y calificación de magnitud/medida física | `gpr0:32`, `gpr0:8..15`, `signos:0.value`, `signos:0..1.value`, `bit:64`, `byte:8` |
| **`..`** | Rango inclusivo sobre bits de un registro o posiciones de un símbolo de `.data` | `gpr0:8..15`, `signos:0..1` |
| **`<...>`** | Especificación de capacidad/ancho en definiciones o entradas | `dt.define<byte:8>(...)`, `arg1<byte:8>` |
| **`{ ... }`** | Bloque legible de declaraciones o instrucciones | `d.run(() -> { ... })` |
| **`[ ... ]`** | Sintaxis retirada desde el rediseño de memoria (`FASM3026`) | `[numA]`, `byte:8 [gpr3]`, `Port[...]` → usar `numA.value`, `símbolo:pos.value` o `port.com1` |

### 3.4 Reglas de oro de las llamadas fluidas

1. **Un solo argumento por verbo de acción:** Las acciones fluidas dentro del cuerpo (`destino.verbo(fuente)`) reciben un único argumento; la coma `,` queda reservada exclusivamente para listas homogéneas (`.inputs(...)`, lista de entradas de `d.run(...)` o lista de bytes en `.value(...)`).
2. **Estado vs. Acción ejecutada:**
   - **Sin paréntesis `()`:** señala una parte física o estado (`gpr0:32`, `frf.zero`, `ipr.current`). No genera instrucción por sí solo.
   - **Con paréntesis `()`:** representa una instrucción real que el procesador ejecuta (`gpr0.copy(...)`, `cpu.halt()`, `ipr.flowStackJump()`).
3. **Prohibido inventar propiedades sobre constructores o registros:** Después de un `.`, el editor y el compilador solo aceptan miembros pertenecientes al tipo del receptor (nunca nombres de usuario como `rt.sumar` o `gpr0.sumar`). Los registros solo tienen valor: no tienen `.value` ni `.address` (ya representan su valor); los símbolos de `.data` se leen con `.value`, `.value.length` o `.address`. Los nombres definidos por el usuario se pasan como identificador dentro de métodos dedicados (`d.id(sumar)`, `c.target(sumar)`).
4. **Una acción por línea en bloques:** En el cuerpo de `d.run(...)` se escribe una instrucción por línea para favorecer la lectura y depuración. En las configuraciones declarativas (`d -> d.id(...).value(...)`) sí se encadenan propiedades del mismo descriptor.

## 4. Modelo de Tipos Físicos (ATM): `bit:N` y `byte:N`

FluentASM no posee tipos abstractos (`int`, `uint`, `float`, `bool`, `char`, `string`, `struct`, `pointer`). Todo contenedor o acceso se mide únicamente mediante dos magnitudes físicas:

| Magnitud | Uso | Contexto válido |
|---|---|---|
| **`bit:N`** | Ancho en bits (`1 byte = 8 bit`) | Anchos de registros, flags, cuentas de desplazamiento (`shiftLeft(bit:3)`), índices de bit (`testBit(bit:7)`) |
| **`byte:N`** | Extensión en bytes; en una fuente de `copy` indica cuántos bytes se leen del origen y se usan en el destino | Memoria (`dt.define<byte:8>`, `byte:1 signos:0.value`), registros (`byte:8 gpr3` = 8 bytes del valor de `gpr3`), reservas de pila (`Stack.reserve(byte:16)`), alineaciones |

Las **porciones de registro** no son magnitudes `bit:N`/`byte:N`: se escriben sobre un `gprN` con `:` (`gprN:32`, `gprN:16`, `gprN:8`, `gprN:64`, `gprN:8..15`) y seleccionan una porción de bits de esa celda física. Su disponibilidad depende del registro y se detalla en [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md). Sobre un símbolo de `.data`, `:` selecciona una posición o un rango inclusivo de bytes (`signos:0`, `signos:0..1`) que se completa con `.value` para leerse.

### 4.1 Múltiplos binarios

Solo potencias de 2 (`1 024`), destinados a capacidades de memoria o reservas:

- `kiloBit`, `megaBit`, `gigaBit`, `teraBit`
- `kiloByte`, `megaByte`, `gigaByte`, `teraByte`

### 4.2 Separación estricta de contextos (Seguridad Tipo 1)

- Usar `byte:N` donde la CPU espera una cuenta de bits o ancho de registro produce error de contexto (`FASM3xxx`).
- Usar `bit:N` donde se espera una extensión o desplazamiento en memoria produce error de contexto (`FASM3xxx`).
- Equivalencia matemática controlada: un valor definido en memoria como `byte:8` ocupa exactamente 64 bits (`bit:64`), por lo que puede transferirse de forma segura hacia o desde un registro de 64 bits.

## 5. Datos, `defaultValue` y Separación de `.execute`

### 5.1 Sin datos duros en `.execute`

Las instrucciones dentro de `.execute(...)` describen flujos y transformaciones, **nunca datos mágicos incrustados** (por ejemplo, `gpr0.copy(42)` o `(gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus 7)` están prohibidos: `FASM2xxx`; las constantes de compilación se escriben `bit:N` o `símbolo.value.length`).

Un literal numérico dentro de `.execute(...)` solo es válido cuando describe **forma o estructura física**:
- Índice de registro (`gpr0`–`gpr15`), porciones (`gpr0:32`, `gpr0:8..15`) y posiciones/rangos de un símbolo de `.data` (`signos:0.value`, `signos:0..1.value`)
- Ancho o capacidad (`bit:3`, `byte:8`) y cantidad de bytes de una fuente dimensionada (`byte:1 signos:0.value`, `byte:8 gpr3`)
- Estado de bandera (`frf.carry(1)`, `frf.carry(0)`)
- Los puertos se referencian con nombre del catálogo tipado por ancho (`port.com1`, `port.pic1`, …), no con literales de dirección

### 5.2 Estado base limpio: `defaultValue`

Cuando dentro de `.execute(...)` se necesita inicializar o limpiar un contenedor a su estado base seguro (todos sus bits en cero) sin escribir un `0` literal:

```fasm
gpr0.copy(defaultValue)
```

El compilador emite la forma física más corta y directa de la arquitectura para poner el contenedor en cero, sin lecturas de memoria externa.

### 5.3 Declaración de valores en `.data(...)`

Los valores concretos viven en `.data(...)` o en recursos externos:

```fasm
.data(dt -> {
    dt.define<byte:8>(d -> d.id(numA).value(10))
    dt.define<byte:10>(d -> d.id(mensaje).value("FluentASM\n"))
    dt.define<byte:64>(d -> d.id(buffer).value(defaultValue))
})
```

- **Símbolo definido en `.data`:** expone tres miembros como fuente directa de `copy`:
  - `numA.value`: contenido del símbolo. Si la capacidad completa no es de 1, 2, 4 u 8 bytes, hay que seleccionar posición o rango (`signos:0.value`, `signos:0..1.value`) o usar `byte:N`.
  - `numA.value.length`: capacidad declarada en bytes como constante de compilación (sustituye al antiguo `numA.length`, que produce `FASM2021` sugiriendo esta forma).
  - `numA.address`: dirección del símbolo (`LEA` RIP-relativo), que sustituye al retirado `loadAddress` (`FASM3012`). No tiene `.length`.
  - Las **posiciones** `símbolo:pos.value` seleccionan 1 byte y los **rangos** `símbolo:a..b.value` son inclusivos (`signos:0..1.value` son 2 bytes: posiciones 0 y 1). Posición o rango fuera de la capacidad declarada producen `FASM3027`.
  - `.address`, `.value` y las posiciones solo se admiten como fuente directa de `copy`; por ejemplo, `(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(gpr1 with limite.value)` se rechaza y debe cargarse antes en un registro auxiliar (`gpr2.copy(limite.value)` y luego `compare(gpr1 with gpr2)`).
  - En `copy`, una fuente más angosta que un registro destino se extiende con ceros; una fuente más ancha que el destino registral produce `FASM3022`.
- **Fuente dimensionada `byte:N`:** indica cuántos bytes se leen del origen y se usan en el destino. `gpr0.copy(byte:1 signos:0.value)` lee `'.'`; `gpr0.copy(byte:2 signos:0..1.value)` lee `".,"`. Sobre un registro (`byte:8 gpr3`) selecciona esa cantidad de bytes del valor de `gpr3`; un registro no es una dirección de memoria.
- **Registros:** solo tienen valor. `gpr3.value` o `gpr3.address` no son válidos (`FASM3014`).
- **Memoria con corchetes retirada:** `[numA]`, `byte:8 [gpr3]`, `Port[...]` y el resto de formas con `[...]` producen `FASM3026` con sugerencia a `.value`/posición/`port.com1`. La escritura a memoria y pila con corchetes queda fuera del alcance actual.

## 6. Rutinas, Contratos y Flujo de Control

### 6.1 Definición de rutinas

Dentro de `.execute(ex -> { ex.routines(rt -> { ... }) })`:

```fasm
rt.define(d -> {
    d.id(sumar)
    d.returns(gpr0)
    d.run((arg1<byte:8>, arg2<byte:8>) -> {
        gpr0.copy(arg1)
        (gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus arg2)
        ipr.flowStackJump()
    })
})
```

- `d.id(nombre)`: identificador único de la rutina.
- `d.returns(registro)`: declara el contrato de retorno (o se omite si la rutina no devuelve valor).
- `d.run(() -> { ... })` o `d.run((arg1<...>, ...) -> { ... })`: bloque de instrucciones. Los argumentos declarados en `d.run` son **alias directos con tamaño verificado** sobre los registros físicos de entrada asignados por la convención de la arquitectura activa; no crean variables ni copias ocultas.
- Si una rutina es la única del programa, puede declararse con `main` o mediante la forma implícita `_`. Si hay varias, `main` (o el símbolo configurado en `.fproj`) es el punto de entrada.

### 6.2 Cierre explícito de rutinas

Toda rutina debe cerrar cada camino de ejecución de forma explícita:
- `ipr.flowStackJump()` — retorna a quien llamó extrayendo la dirección de la pila (`Stack`).
- `cpu.halt()` — detiene el procesador (válido en rutinas *bare metal* que no retornan a ningún arrancador superior).

### 6.3 Llamadas con contrato visible (`ipr.flowCall`)

Para invocar una rutina que recibe entradas y produce salida:

```fasm
ipr.flowCall(c -> c.target(sumar).inputs(gpr1, gpr2).output(gpr0))
```

Si la rutina no recibe entradas ni devuelve valor, puede abreviarse:

```fasm
ipr.flowCall(miRutina)
```

**Reglas de Seguridad Tipo 1 en `flowCall`:**
1. El compilador verifica que cada registro listado en `.inputs(...)` haya sido cargado previamente con un tamaño compatible con la rutina destino.
2. El compilador verifica que `.output(...)` coincida con `d.returns(...)` de la rutina destino.
3. **Invalidación lógica post-llamada:** al regresar de `ipr.flowCall(...)`, el compilador marca lógicamente los registros usados en `.inputs(...)` como consumidos/no confiables (sin insertar instrucciones ocultas). Si se intenta volver a leerlos sin recargarlos antes, se emite error de compilación.

### 6.4 Saltos, etiquetas locales y condiciones (`ipr` y `frf`)

Las etiquetas locales llevan prefijo `@` y solo son visibles dentro de su rutina:

```fasm
@bucle:
    // instrucciones
    ipr.flowJump(@bucle if frf.notEqual)
```

Las condiciones consultan el registro de banderas `frf`:
- **Banderas físicas directas:** `frf.zero`, `frf.carry`, `frf.overflow`, `frf.parity` (precedibles por `not`, p. ej. `not frf.zero`).
- **Alias legibles equivalentes (sin signo):** `frf.equal`, `frf.notEqual`, `frf.below`, `frf.belowOrEqual`, `frf.above`, `frf.aboveOrEqual`.
- No se ofrecen comparaciones con signo (`frf.less`, `frf.lessOrEqual`, `frf.greater`, `frf.greaterOrEqual`) ni `frf.sign`.

El compilador rastrea qué instrucciones definen o dejan indefinida cada bandera; leer una bandera indefinida en un salto condicional produce error (`FASM4xxx`).

### 6.5 Bucles con contador completo (`flowLoop`)

`flowLoop` declara en su receptor la tupla explícita de efectos que realiza: `(ipr; gpr1.decrement).flowLoop(@etiqueta)`. El contador es `gpr1` completo (64 bits, con `REX.W`), debe estar cargado antes del bucle (`FASM5006`) y queda modificado tras él. La forma antigua `ipr.flowLoop(@etiqueta)` y las anotaciones de efectos que el verbo no realiza se rechazan con `FASM4001`; la etiqueta es local y debe caber en `rel8` (`FASM4022`).

## 7. Verbos Comunes

Los siguientes verbos forman la base común del lenguaje (el soporte exacto, registros válidos y codificación por arquitectura se detallan en cada documento de CPU):

| Grupo | Verbos |
|---|---|
| **Transferencia y memoria** | `copy`, `exchange`, `conditionalCopy`, `copyBlock`, `fillBlock` |
| **Aritmética entera** | `add` (`ADD`/`ADC`), `sub`, `subWithBorrow`, `increment`, `decrement`, `negate`, `multiply`, `divide`, `compare` |
| **Lógica y bits** | `and`, `or`, `xor`, `not`, `test`, `shiftLeft`, `shiftRightLogical`, `rotateLeft`, `rotateRight`, `testBit`, `setBit`, `clearBit`, `toggleBit` |
| **Banderas (`frf`)** | `carry(1 \| 0 \| not)`, `direction(1 \| 0)`, `interrupt(1 \| 0)` |
| **Flujo (`ipr`)** | `flowJump`, `flowCall`, `flowStackJump`, `flowLoop` |
| **Pila (`Stack`)** | `Stack.push`, `pop(Stack)`, `Stack.reserve`, `Stack.release` |
| **Hardware (*bare metal*)** | `cpu.noOperation`, `cpu.pause`, `cpu.halt`, `port.outputIO`, `port.inputIO` |

> `loadAddress` se retiró en favor de `gprN.copy(símbolo.address)`. Los puertos con corchetes `Port[...]` y el acceso a memoria con `[...]` se retiraron (`FASM3026`); la E/S por puertos es explícita: `port.outputIO(address <direccion> value gpr0:8|16|32)` (OUT) y `port.inputIO(address <direccion> into gpr0:8|16|32)` (IN), con `address` limitado a `gpr2:16` (DX) o puertos de 1 byte del catálogo y la dirección del puerto cargada de forma explícita con `gpr2.copy(port.X)` (`proposal-0038`). Las formas antiguas `port.X.copy(...)` / `gpr0:N.copy(port.X)` se retiraron (`FASM3012`). La escritura a memoria y pila con corchetes queda fuera del alcance actual.

> `multiply` y `divide` son verbos comunes con receptor de **par de registros** en la forma canónica `(gpr2;gpr0)` (alto;bajo) y un único argumento fuente; en x64 emiten `MUL`/`DIV` sin signo. `flowLoop` usa la tupla de efectos `(ipr; gpr1.decrement)` y su contador es `gpr1` completo. No existen `multiplyWide`, `divideSigned` ni `signExtend`, y no se exponen instrucciones con signo (`IMUL`, `IDIV`, `CQO`, `MOVSX`/`MOVSXD`, `SAR`) ni comparaciones con signo (`JL`/`JGE`/`JLE`/`JG`). `copy` es el único verbo de transferencia con cambio de ancho: extiende con ceros cuando la fuente es más angosta que un registro destino y rechaza con `FASM3022` una fuente más ancha que el destino o que la capacidad de memoria; no existe `copyUnsigned`.

> **Inmediatos de magnitud:** `add` admite `bit:N` y `símbolo.value.length` (capacidad declarada en bytes como constante de compilación), coherente con `shiftLeft(bit:N)` y `testBit(bit:N)`: `bit:N` es cantidad, no ancho, y `byte:N` se rechaza (`FASM3020`). Los rangos dependen del ancho del destino y se detallan en [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md) §5.2. La extracción de campos de bits con posición dinámica (`bitExtract<bit:N>(from … control …)`) es un verbo por arquitectura: en x64 emite `SHRX` (BMI2, siempre disponible en el target estándar de ISA completa) y se documenta en [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md) §5.3.

> **Prueba lógica sin destino:** `test` usa el receptor exacto `(frf.zero; frf.parity; frf.carry(0); frf.overflow(0))`; admite `test(gprN)` para auto-prueba o `test(value gprN mask gprM|bit:N)`. `value` y `mask` son palabras contextuales solo dentro de esta forma; `mask bit:N` acepta un único bit y los anchos/rangos físicos se detallan en la guía x64. La sintaxis antigua `gprN.test(...)` se retiró (`FASM3012`), pues ningún GPR se modifica.

> **Suma física y unificada (`ADD` y `ADC`):** `add` usa el receptor exacto `(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)` y la forma `add(op1 plus op2)` para `ADD` o `add(op1 plus op2 plus frf.carry)` para `ADC`. `plus` es palabra contextual válida solo dentro de `add(...)` y fija el orden de los operandos; en x64 `op1` debe coincidir exactamente con `dst` (sin `MOV` oculto), `gpr4` (`Stack`) queda reservado a `Stack.reserve`/`Stack.release`, y `defaultValue` solo es válido como `op2` en `ADC` (`ADC r, 0`). El segundo operando puede ser un `gpr` del mismo ancho, `bit:N` o `símbolo.value.length`. Las formas antiguas `gprN.add(...)` y `gprN.addWithCarry(...)` se retiraron (`FASM3012`) porque ningún `add` ocurre sin mutar `frf`.

> **Comparación sin destino:** `compare` usa el receptor exacto `(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust)` y la forma `compare(op1 with op2)`: calcula `op1 - op2` descartando el resultado numérico y definiendo las cinco banderas expuestas (`ZF`, `CF`, `OF`, `PF` y `AF`; `SF` se actualiza físicamente pero no se expone). `with` es una palabra contextual válida solo dentro de `compare(...)` y fija el orden asimétrico de la resta: tras la comparación, `ipr.flowJump(@ciclo if frf.below)` se lee como «si `op1` está por debajo de `op2`». Ambos operandos son registros `gpr` de solo lectura del mismo ancho; la sintaxis antigua `gprN.compare(...)` se retiró (`FASM3012`) porque ningún GPR se modifica. No hay auto-comparación útil (`CMP r, r` siempre da cero): para comprobar si un registro vale cero sigue siendo canónico `test(gprN)`.

## 8. Gramática Formal Común (EBNF resumida)

```ebnf
archivo          = nombreProyecto , [ seccionData ] , seccionExecute , ".initialize()" ;
nombreProyecto   = identificador ;

seccionData      = ".data" , "(" , ident , "->" , "{" , { defDato } , "}" , ")" ;
defDato          = ident , ".define" , "<" , magnitud , ">" , "(" , ident , "->" , cadenaConfigDato , ")" ;

seccionExecute   = ".execute" , "(" , ident , "->" , "{" , bloqueRutinas , "}" , ")" ;
bloqueRutinas    = ident , ".routines" , "(" , ( ident , "->" , "{" , { defRutina } , "}"
                                               | "_" , "->" , "{" , { sentencia } , "}" ) , ")" ;

defRutina        = ident , ".define" , "(" , ident , "->" , "{" , configRutina , "}" , ")" ;
configRutina     = ident , ".id" , "(" , ident , ")"
                 , [ ident , ".returns" , "(" , receptor , ")" ]
                 , ident , ".run" , "(" , firmaRun , "->" , "{" , { sentencia } , "}" , ")" ;

firmaRun         = "()"
                 | "(" , paramRutina , { "," , paramRutina } , ")" ;
paramRutina      = ident , "<" , magnitud , ">" ;

sentencia        = etiqueta | accion | accionPuerto ;
etiqueta         = "@" , identificador , ":" ;
accion           = accionTest | accionCompare | accionAdd
                 | receptor , "." , verbo , "(" , [ argumento ] , ")" ;
accionTest       = receptorTest , "." , "test" , "(" , argumentoTest , ")" ;
receptorTest     = "(" , "frf.zero" , ";" , "frf.parity" , ";" , "frf.carry(0)" , ";" , "frf.overflow(0)" , ")" ;
argumentoTest    = operandoReg
                 | "value" , operandoReg , "mask" , ( operandoReg | "bit:" , entero ) ;
accionAdd        = receptorAdd , "." , "add" , "(" , argumentoAdd , ")" ;
receptorAdd      = "(" , operandoReg , ";" , "frf.zero" , ";" , "frf.carry" , ";"
                 , "frf.overflow" , ";" , "frf.parity" , ";" , "frf.adjust" , ")" ;
argumentoAdd     = operandoReg , "plus" , ( operandoReg | "bit:" , entero | simbolo , ".value.length" | "defaultValue" )
                 , [ "plus" , "frf.carry" ] ;
accionCompare    = receptorCompare , "." , "compare" , "(" , argumentoCompare , ")" ;
receptorCompare  = "(" , "frf.zero" , ";" , "frf.carry" , ";" , "frf.overflow" , ";"
                 , "frf.parity" , ";" , "frf.adjust" , ")" ;
argumentoCompare = operandoReg , "with" , operandoReg ;
operandoReg      = "gpr" , entero , [ ":" , entero , [ ".." , entero ] ] ;

accionPuerto     = "port" , "." , ( "outputIO" | "inputIO" ) , "("
                 , "address" , fuente , ( "value" | "into" ) , fuente , ")" ;

receptor         = identificador , { "." , identificador }
                 | "gpr" , entero , ":" , entero , [ ".." , entero ]
                 | identificador , ":" , entero , [ ".." , entero ] , ".value"
                 | identificador , "." , ( "value" | "address" | "value" , "." , "length" )
                 | "port" , "." , identificador
                 | "(" , receptor , ";" , receptor , ")" ;

argumento        = fuente , [ "if" , condicion ]
                 | constructorLlamada ;

constructorLlamada = ident , "->" , ident , ".target" , "(" , ident , ")"
                   , [ ".inputs" , "(" , listaHomogenea , ")" ]
                   , [ ".output" , "(" , receptor , ")" ] ;

fuente           = "defaultValue"
                 | receptor
                 | "byte" , ":" , entero , fuente
                 | magnitud
                 | "@" , identificador
                 | identificador
                 | "0" | "1" | "not" ;

magnitud         = unidad , ":" , entero ;
unidad           = "bit" | "byte"
                 | "kiloBit" | "megaBit" | "gigaBit" | "teraBit"
                 | "kiloByte" | "megaByte" | "gigaByte" | "teraByte" ;
```

## 9. Portabilidad y Unificación Multi-Arquitectura

Para mantener el diseño honesto y evitar abstracciones inventadas sin respaldo en hardware real:

1. **Ya unificado desde la Fase 1:** la estructura de proyecto `.fproj` + `sourcesCode.fasm`, el modelo `bit`/`byte`, la prohibición de datos duros en `.execute`, `defaultValue`, el patrón `destino.verbo(fuente)`, los contratos `ipr.flowCall(c -> ...)` y los verbos comunes (§7).
2. **Específico por arquitectura:** el archivo físico de registros (`gpr0`–`gpr15` en x64) y sus porciones se toman de la guía de la arquitectura destino ([FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md)). Lo mismo vale para direccionamiento, banderas, endianness, alineación, convención de llamada y codificación.
3. **Un lenguaje, no varios:** no se crea una sintaxis distinta por CPU. El compilador selecciona un **descriptor de target** a partir de `architecture` y el mismo fuente común se traduce al backend correspondiente.
4. **Mismo resultado observable, no mismos bytes:** un programa escrito solo con el núcleo común debe producir el mismo efecto en todas las arquitecturas soportadas. Los bytes, registros físicos y codificaciones pueden diferir; la verificación se hace ejecutando cada imagen en su entorno real o emulado.
5. **Intrínsecos explícitos:** una capacidad exclusiva de una arquitectura se expone como verbo documentado en su guía. Si el target no la soporta, el compilador emite un diagnóstico; no hay respaldo oculto ni traducción silenciosa que altere el resultado.
6. **Consolidación en Fase 3:** con x64 y una segunda arquitectura real (ARM64 o RISC-V en QEMU), se revisará si algún verbo común depende accidentalmente de x64 y se ajustará la frontera común/específico sin romper los programas portables.
7. **Binarios por target:** cada arquitectura produce su propia imagen plana, sin cabecera ni metadatos. El mapa y la auditoría son externos; un `.bin` de Partes es un concepto distinto, componible y de una fase posterior, no un `.x64` renombrado.

## 10. Diagnósticos Comunes (Resumen)

| Rango | Qué valida |
|---|---|
| `FASM1xxx` | Errores léxicos o sintácticos (paréntesis, llaves, flujo *type-state* incompleto) |
| `FASM2xxx` | Nombre de proyecto vs `.fproj`, duplicados, datos duros prohibidos dentro de `.execute(...)`, miembros inválidos de `.data` (`FASM2021`) y puerto desconocido (`FASM2013`) |
| `FASM3xxx` | Mezcla inválida entre `bit` y `byte` (`FASM3020` en `add` con `byte:N`), anchos o porciones incompatibles (`FASM3022` también exige anchos iguales en `test(value … mask …)`, `compare` y los operandos GPR de `add`), nombres legacy prohibidos (`FASM3012`, incluido `gprN.test(...)`, `gprN.compare(...)`, `gprN.add(...)`, `gprN.addWithCarry(...)`, `loadAddress`, las magnitudes `Bit`/`Byte` y las formas de puerto `port.X.copy(...)` / `gpr0:N.copy(port.X)`), conflicto `:8..15` + `REX` (`FASM3002`), sintaxis de corchetes retirada (`FASM3026`), posición de `.data` fuera de capacidad (`FASM3027`) e inmediatos/magnitudes fuera de rango (`FASM3024`, incluido `mask bit:N` y el inmediato de `add` fuera del rango físico del destino) |
| `FASM4xxx` | Verbo no válido para el receptor o miembro de `.data` fuera de `copy`, receptor/forma incorrectos para `test`, `compare` y `add` (tuplas exactas, `op1 with op2` y `op1 plus op2 [plus frf.carry]`), direccionamiento inválido, lectura de bandera indefinida (`FASM4012`, incluido `plus frf.carry` y banderas anteriores a `Stack.reserve`/`release`) y operandos inválidos de `port.outputIO`/`port.inputIO` |
| `FASM5xxx` | Desajuste en contrato de `ipr.flowCall`, lectura de registro invalidado tras llamada o de operando de `test`/`compare`/`add` sin recargar (`FASM5003`), contador de `flowLoop` o registros de `test`/`compare`/`add`/dirección/dato de puertos usados antes de ser cargados (`FASM5006`), pila desalineada |
| `FASM9xxx` | Error interno del compilador |
