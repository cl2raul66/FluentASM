# Referencia de sintaxis de FluentASM (Común)

> **Documento compartido.** Define la sintaxis, el modelo de tipos físicos, las reglas de flujo *type-state*, los contratos y los verbos comunes a **todas** las arquitecturas soportadas por FluentASM.
> Los registros físicos concretos, modos de direccionamiento propios y codificación a bytes de cada procesador se definen en su documento específico (para x64, véase [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md)).

## 1. Propósito de la capa común

FluentASM separa lo que es **universal en la programación de máquinas** (cómo se estructura un programa, cómo se miden bits y bytes, cómo fluyen los datos, cómo se definen contratos entre rutinas y cómo se garantiza la Seguridad Tipo 1) de lo que pertenece a **una CPU concreta** (cuántos registros físicos tiene, cómo se llaman, qué instrucciones exclusivas posee, cómo codifica y qué convención de llamada usa).

Todo lo definido en este documento busca que un programa que utilice únicamente construcciones comunes produzca el **mismo resultado observable** sin importar la arquitectura destino, verificándose mediante pruebas equivalentes cuando se incorporen nuevas arquitecturas (Fase 3).

La frontera es deliberada:

- **Núcleo común (este documento):** estructura `Proyecto.data(...).execute(...).initialize()`, modelo `Bit`/`Byte`, datos y `defaultValue`, contratos de llamada, reglas de flujo, verbos comunes y diagnósticos portables.
- **Documento de arquitectura (por ejemplo, [`FLUENT_SYNTAX_X64.md`](FLUENT_SYNTAX_X64.md)):** registros físicos, porciones, anchos reales, direccionamiento, banderas, endianness, alineación, convención de llamada, codificación y catálogo mínimo.
- **Intrínsecos de target:** instrucciones o recursos que solo existen en una CPU. Se documentan en su arquitectura, son explícitos y el compilador los rechaza cuando el target no los soporta. No cambian la sintaxis común ni se traducen en silencio a otra cosa.

## 2. Proyecto y estructura de un archivo `sourcesCode.fasm`

### 2.1 Vínculo con `.fproj`

En Fase 1, cada proyecto vive en su propio directorio (`src/<nombreProyecto>/`) con dos archivos principales:

- `<nombreProyecto>.fproj`: configuración del proyecto en texto simple legible (nombre del proyecto, arquitectura objetivo, archivos fuente, punto de entrada).
- `sourcesCode.fasm`: código fuente cuyo identificador raíz **debe coincidir** con el nombre declarado en el `.fproj`.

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
        dt.define<Byte:8>(d -> d.id(numA).value(10))
        dt.define<Byte:8>(d -> d.id(numB).value(20))
    })
    .execute(ex -> {
        ex.routines(rt -> {

            rt.define(d -> {
                d.id(main)
                d.returns(gpr0)
                d.run(() -> {
                    gpr1.copy([numA])
                    gpr2.copy([numB])
                    ipr.flowCall(c -> c.target(sumar).inputs(gpr1, gpr2).output(gpr0))
                    ipr.flowStackJump()
                })
            })

            rt.define(d -> {
                d.id(sumar)
                d.returns(gpr0)
                d.run((arg1<Byte:8>, arg2<Byte:8>) -> {
                    gpr0.copy(arg1)
                    gpr0.add(arg2)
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
| Otras unidades, magnitudes y palabras clave físicas | `PascalCase` | `Stack`, `Cpu`, `Port`, `Bit`, `Byte` |
| Verbos, miembros y porciones | `camelCase` y operador `:` | `copy`, `add`, `flowCall`, `gpr0:32`, `gpr0:8..15` |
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
| **`(x, y)`** | Lista homogénea del mismo tipo y en orden | `.inputs(gpr1, gpr2)`, `(arg1<Byte:8>, arg2<Byte:8>)` |
| **`(x;y)`** | Par ordenado `(alto;bajo)` para `multiply`/`divide`, o tupla de efectos para `flowLoop` | `(gpr2;gpr0).multiply(gpr3)`, `(ipr; gpr1.decrement).flowLoop(@lbl)` |
| **`.`** | Navegación *type-state*, acceso a miembro/bandera o invocación de acción | `frf.zero`, `ipr.current`, `gpr0.copy(...)` |
| **`:`** | Porción de `gprN` y calificación de magnitud/medida física | `gpr0:32`, `gpr0:8..15`, `Bit:64`, `Byte:8` |
| **`<...>`** | Especificación de capacidad/ancho en definiciones o entradas | `dt.define<Byte:8>(...)`, `arg1<Byte:8>` |
| **`{ ... }`** | Bloque legible de declaraciones o instrucciones | `d.run(() -> { ... })` |
| **`[ ... ]`** | Contenido de memoria o dirección de puerto | `[numA]`, `Byte:8 [gpr3]`, `Port[...]` |

### 3.4 Reglas de oro de las llamadas fluidas

1. **Un solo argumento por verbo de acción:** Las acciones fluidas dentro del cuerpo (`destino.verbo(fuente)`) reciben un único argumento; la coma `,` queda reservada exclusivamente para listas homogéneas (`.inputs(...)`, lista de entradas de `d.run(...)` o lista de bytes en `.value(...)`).
2. **Estado vs. Acción ejecutada:**
   - **Sin paréntesis `()`:** señala una parte física o estado (`gpr0:32`, `frf.zero`, `ipr.current`). No genera instrucción por sí solo.
   - **Con paréntesis `()`:** representa una instrucción real que el procesador ejecuta (`gpr0.copy(...)`, `Cpu.halt()`, `ipr.flowStackJump()`).
3. **Prohibido inventar propiedades sobre constructores o registros:** Después de un `.`, el editor y el compilador solo aceptan miembros pertenecientes al tipo del receptor (nunca nombres de usuario como `rt.sumar` o `gpr0.sumar`). Los nombres definidos por el usuario se pasan como identificador dentro de métodos dedicados (`d.id(sumar)`, `c.target(sumar)`).
4. **Una acción por línea en bloques:** En el cuerpo de `d.run(...)` se escribe una instrucción por línea para favorecer la lectura y depuración. En las configuraciones declarativas (`d -> d.id(...).value(...)`) sí se encadenan propiedades del mismo descriptor.

## 4. Modelo de Tipos Físicos (ATM): `Bit:N` y `Byte:N`

FluentASM no posee tipos abstractos (`int`, `uint`, `float`, `bool`, `char`, `string`, `struct`, `pointer`). Todo contenedor o acceso se mide únicamente mediante dos magnitudes físicas:

| Magnitud | Uso | Contexto válido |
|---|---|---|
| **`Bit:N`** | Ancho en bits (`1 Byte = 8 Bit`) | Anchos de registros, flags, cuentas de desplazamiento (`shiftLeft(Bit:3)`), índices de bit (`testBit(Bit:7)`) |
| **`Byte:N`** | Extensión en bytes | Memoria (`dt.define<Byte:8>`, `Byte:8 [gpr3]`), reservas de pila (`Stack.reserve(Byte:16)`), alineaciones |

Las **porciones de registro** no son magnitudes `Bit:N`/`Byte:N`: se escriben sobre un `gprN` con `:` (`gprN:32`, `gprN:16`, `gprN:8`, `gprN:64`, `gprN:8..15`) y seleccionan una porción de bits de esa celda física. Su disponibilidad depende del registro y se detalla en [FLUENT_SYNTAX_X64.md](FLUENT_SYNTAX_X64.md).

### 4.1 Múltiplos binarios

Solo potencias de 2 (`1 024`), destinados a capacidades de memoria o reservas:

- `KiloBit`, `MegaBit`, `GigaBit`, `TeraBit`
- `KiloByte`, `MegaByte`, `GigaByte`, `TeraByte`

### 4.2 Separación estricta de contextos (Seguridad Tipo 1)

- Usar `Byte:N` donde la CPU espera una cuenta de bits o ancho de registro produce error de contexto (`FASM3xxx`).
- Usar `Bit:N` donde se espera una extensión o desplazamiento en memoria produce error de contexto (`FASM3xxx`).
- Equivalencia matemática controlada: un valor definido en memoria como `Byte:8` ocupa exactamente 64 bits (`Bit:64`), por lo que puede transferirse de forma segura hacia o desde un registro de 64 bits.

## 5. Datos, `defaultValue` y Separación de `.execute`

### 5.1 Sin datos duros en `.execute`

Las instrucciones dentro de `.execute(...)` describen flujos y transformaciones, **nunca datos mágicos incrustados** (por ejemplo, `gpr0.copy(42)` o `gpr0.add(7)` están prohibidos: `FASM2xxx`).

Un literal numérico dentro de `.execute(...)` solo es válido cuando describe **forma o estructura física**:
- Índice de registro (`gpr0`–`gpr15`) y porciones asociadas (`gpr0:32`, `gpr0:8..15`)
- Ancho o capacidad (`Bit:3`, `Byte:8`)
- Desplazamiento de dirección (`[gpr5 - 16]`)
- Estado de bandera (`frf.carry(1)`, `frf.carry(0)`)
- Dirección de puerto hardware (`Port[0x03F8]`)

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
    dt.define<Byte:8>(d -> d.id(numA).value(10))
    dt.define<Byte:10>(d -> d.id(mensaje).value("FluentASM\n"))
    dt.define<Byte:64>(d -> d.id(buffer).value(defaultValue))
})
```

- **Símbolo definido en `.data`:** al leerlo o escribirlo en `.execute` mediante `[numA]`, el compilador ya conoce su capacidad (`Byte:8`). En `copy`, una fuente más angosta que un registro destino se extiende con ceros; una fuente más ancha que el destino registral produce `FASM3022`. En un almacén, la capacidad del destino manda y la fuente debe caber en ella (`FASM3022` si no cabe); si es más angosta solo se escriben sus bytes, sin rellenar el resto.
- **Dirección genérica en registro:** cuando se accede a memoria mediante la dirección contenida en un registro (`[gpr3]` o `[gpr3 + 8]`), es obligatorio anteponer la capacidad exacta: `Byte:8 [gpr3]`.
- **Dirección del símbolo:** para cargar la dirección en sí misma (y no su contenido), se usa `loadAddress(numA)`.

## 6. Rutinas, Contratos y Flujo de Control

### 6.1 Definición de rutinas

Dentro de `.execute(ex -> { ex.routines(rt -> { ... }) })`:

```fasm
rt.define(d -> {
    d.id(sumar)
    d.returns(gpr0)
    d.run((arg1<Byte:8>, arg2<Byte:8>) -> {
        gpr0.copy(arg1)
        gpr0.add(arg2)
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
- `Cpu.halt()` — detiene el procesador (válido en rutinas *bare metal* que no retornan a ningún arrancador superior).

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
| **Transferencia y memoria** | `copy`, `loadAddress`, `exchange`, `conditionalCopy`, `copyBlock`, `fillBlock` |
| **Aritmética entera** | `add`, `sub`, `addWithCarry`, `subWithBorrow`, `increment`, `decrement`, `negate`, `multiply`, `divide`, `compare` |
| **Lógica y bits** | `and`, `or`, `xor`, `not`, `test`, `shiftLeft`, `shiftRightLogical`, `rotateLeft`, `rotateRight`, `testBit`, `setBit`, `clearBit`, `toggleBit` |
| **Banderas (`frf`)** | `carry(1 \| 0 \| not)`, `direction(1 \| 0)`, `interrupt(1 \| 0)` |
| **Flujo (`ipr`)** | `flowJump`, `flowCall`, `flowStackJump`, `flowLoop` |
| **Pila (`Stack`)** | `Stack.push`, `pop(Stack)`, `Stack.reserve`, `Stack.release` |
| **Hardware (*bare metal*)** | `Cpu.noOperation`, `Cpu.pause`, `Cpu.halt`, `Port[...]` |

> `multiply` y `divide` son verbos comunes con receptor de **par de registros** en la forma canónica `(gpr2;gpr0)` (alto;bajo) y un único argumento fuente; en x64 emiten `MUL`/`DIV` sin signo. `flowLoop` usa la tupla de efectos `(ipr; gpr1.decrement)` y su contador es `gpr1` completo. No existen `multiplyWide`, `divideSigned` ni `signExtend`, y no se exponen instrucciones con signo (`IMUL`, `IDIV`, `CQO`, `MOVSX`/`MOVSXD`, `SAR`) ni comparaciones con signo (`JL`/`JGE`/`JLE`/`JG`). `copy` es el único verbo de transferencia con cambio de ancho: extiende con ceros cuando la fuente es más angosta que un registro destino y rechaza con `FASM3022` una fuente más ancha que el destino o que la capacidad de memoria; no existe `copyUnsigned`.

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

sentencia        = etiqueta | accion ;
etiqueta         = "@" , identificador , ":" ;
accion           = receptor , "." , verbo , "(" , [ argumento ] , ")" ;

receptor         = identificador , { "." , identificador }
                 | identificador , ":" , entero , [ ".." , entero ]
                 | magnitud , "[" , exprDireccion , "]"
                 | "(" , receptor , ";" , receptor , ")"
                 | "Port" , "[" , ( identificador | entero | receptor ) , "]" ;

argumento        = fuente , [ "if" , condicion ]
                 | constructorLlamada ;

constructorLlamada = ident , "->" , ident , ".target" , "(" , ident , ")"
                   , [ ".inputs" , "(" , listaHomogenea , ")" ]
                   , [ ".output" , "(" , receptor , ")" ] ;

fuente           = "defaultValue"
                 | receptor
                 | "[" , identificador , "]"
                 | magnitud
                 | "@" , identificador
                 | identificador
                 | "0" | "1" | "not" ;

magnitud         = unidad , ":" , entero ;
unidad           = "Bit" | "Byte"
                 | "KiloBit" | "MegaBit" | "GigaBit" | "TeraBit"
                 | "KiloByte" | "MegaByte" | "GigaByte" | "TeraByte" ;
```

## 9. Portabilidad y Unificación Multi-Arquitectura

Para mantener el diseño honesto y evitar abstracciones inventadas sin respaldo en hardware real:

1. **Ya unificado desde la Fase 1:** la estructura de proyecto `.fproj` + `sourcesCode.fasm`, el modelo `Bit`/`Byte`, la prohibición de datos duros en `.execute`, `defaultValue`, el patrón `destino.verbo(fuente)`, los contratos `ipr.flowCall(c -> ...)` y los verbos comunes (§7).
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
| `FASM2xxx` | Nombre de proyecto vs `.fproj`, duplicados, datos duros prohibidos dentro de `.execute(...)` |
| `FASM3xxx` | Mezcla inválida entre `Bit` y `Byte`, anchos o porciones incompatibles, nombres legacy prohibidos |
| `FASM4xxx` | Verbo no válido para el receptor, direccionamiento inválido, lectura de bandera indefinida en salto |
| `FASM5xxx` | Desajuste en contrato de `ipr.flowCall`, lectura de registro invalidado tras llamada, pila desalineada |
| `FASM9xxx` | Error interno del compilador |
