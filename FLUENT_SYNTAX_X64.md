# Referencia de sintaxis de FluentASM — x64 (Fase 1: *Bare Metal*)

> **Documento específico de arquitectura x64.** Define los registros físicos, modos de direccionamiento, convención de llamadas, reglas de codificación y el **Catálogo Mínimo Viable** para programar en x64 *bare metal* durante la Fase 1.
> Para la sintaxis común, estructura `Proyecto.data(...).execute(...).initialize()`, modelo `bit`/`byte` y reglas de flujo, véase [FLUENT_SYNTAX.md](FLUENT_SYNTAX.md).


## 1. Alcance en Fase 1

Este documento cubre **únicamente** la base implementable de la **Fase 1** sobre x64 de 64 bits sin sistema operativo previo (*bare metal*, imagen plana `.x64`).

Las extensiones avanzadas del procesador (SIMD/AVX, coma flotante x87, registros de segmento/control/depuración/MSR, virtualización y ejecutables PE/ELF) quedan explícitamente diferidas a la §9 para fases posteriores.


## 2. Registros x64 (Fase 1)

### 2.1 Registros de Propósito General (`gpr0`–`gpr15`)

Cada `gprN` es una celda física de **64 bits**. Las porciones con `:` (`gprN:32`, `gprN:16`, `gprN:8`, `gprN:8..15`) son **porciones sobre esa misma celda**, no registros independientes. `gprN:64` equivale a `gprN` (porción completa).

La nomenclatura canónica de los registros de propósito general es **camelCase** (`gpr0`–`gpr15`) y la de las unidades de estado es minúscula (`ipr`, `frf`). Los nombres históricos `GprN` (`Gpr0`–`Gpr15`), `Ipr`, `Frf` y los nombres `Rax`, `Eax`, `Rcx`, `R8d`, etc. son **legacy** y producen el diagnóstico `FASM3012` con sugerencia al nombre canónico (`ipr`, `frf`, `gprN` o la porción equivalente).

```fasm
gpr0              // 64 bits (Rax) — porción completa
gpr0:64           // equivalente a gpr0
gpr0:32           // bits 31..0 (Eax)
gpr0:16           // bits 15..0 (Ax)
gpr0:8            // bits 7..0 (Al)
gpr0:8..15        // bits 15..8 (Ah); solo gpr0–gpr3
(gpr2;gpr0)       // par ordenado (alto;bajo) para multiply/divide
```

- **Porciones válidas:** `gprN`, `gprN:32`, `gprN:16`, `gprN:8`, `gprN:64` y `gprN:8..15`. `gprN:8..15` **solo existe en `gpr0`–`gpr3`**.
- **Sintaxis de porciones:** siempre con `:`; la forma antigua con punto (`gpr0.low32`, `gpr0.low8`, `gpr0.high8`, etc.) produce `FASM3014` con sugerencia a la porción canónica.
- **Pares de registros:** `(gpr2;gpr0)` es el par canónico `(alto;bajo)` que consumen `multiply` y `divide` (equivale a `RDX:RAX`). El separador del par es `;`; `,` sigue reservado exclusivamente para listas homogéneas. El par invertido `(gpr0;gpr2)` no es canónico y se rechaza (`FASM4001`). El par solo admite registros completos (`gprN` o `gprN:64`); no admite porciones.

| Canónico | Ref. hardware (solo verificación) | Porciones válidas | Rol en Fase 1 |
|---|---|---|---|
| `gpr0` | `RAX` | `gprN`, `:64`, `:32`, `:16`, `:8`, `:8..15` | Retorno principal; acumulador en `multiply`/`divide` y en E/S por puerto (AL/AX/EAX); volátil |
| `gpr1` | `RCX` | `gprN`, `:64`, `:32`, `:16`, `:8`, `:8..15` | Entrada 1; contador de `flowLoop` (completo, 64 bits, con `REX.W`) y de `copyBlock`; conteo de desplazamientos/rotaciones con `gpr1:8`; volátil |
| `gpr2` | `RDX` | `gprN`, `:64`, `:32`, `:16`, `:8`, `:8..15` | Entrada 2; mitad alta/resto en `multiply`/`divide`; volátil (el codificador usa DX internamente para `port.com1`/`port.com2`) |
| `gpr3` | `RBX` | `gprN`, `:64`, `:32`, `:16`, `:8`, `:8..15` | Preservado por el llamado (*callee-saved*) |
| `gpr4` | `RSP` | `gprN`, `:64`, `:32`, `:16`, `:8` | Puntero de pila (`Stack`); **no** usable como índice SIB |
| `gpr5` | `RBP` | `gprN`, `:64`, `:32`, `:16`, `:8` | Puntero de marco; base sin desplazamiento emite `disp8 = 0`; preservado (*callee-saved*) |
| `gpr6` | `RSI` | `gprN`, `:64`, `:32`, `:16`, `:8` | Puntero origen en `copyBlock`; preservado (*callee-saved*) |
| `gpr7` | `RDI` | `gprN`, `:64`, `:32`, `:16`, `:8` | Puntero destino en `copyBlock`/`fillBlock`; preservado (*callee-saved*) |
| `gpr8` | `R8` | `gprN`, `:64`, `:32`, `:16`, `:8` | Entrada 3; volátil |
| `gpr9` | `R9` | `gprN`, `:64`, `:32`, `:16`, `:8` | Entrada 4; volátil |
| `gpr10` | `R10` | `gprN`, `:64`, `:32`, `:16`, `:8` | Volátil |
| `gpr11` | `R11` | `gprN`, `:64`, `:32`, `:16`, `:8` | Volátil |
| `gpr12` | `R12` | `gprN`, `:64`, `:32`, `:16`, `:8` | Base de memoria exige byte SIB; preservado (*callee-saved*) |
| `gpr13` | `R13` | `gprN`, `:64`, `:32`, `:16`, `:8` | Base sin desplazamiento emite `disp8 = 0`; preservado (*callee-saved*) |
| `gpr14` | `R14` | `gprN`, `:64`, `:32`, `:16`, `:8` | Preservado (*callee-saved*) |
| `gpr15` | `R15` | `gprN`, `:64`, `:32`, `:16`, `:8` | Preservado (*callee-saved*) |

> **Nota:** Usar nombres históricos (`Rax`, `Gpr0`, `Eax`, `Rcx`, `R8d`, etc.) en código `.fasm` emite el error `FASM3012` con la sugerencia al nombre canónico. `GprN` no es canónico: se escribe `gprN`.

### 2.2 Reglas físicas de las porciones

| Porción | Bits | Efecto al escribir sobre `gprN` |
|---|---|---|
| `gprN` / `gprN:64` | 0–63 | Reemplaza los 64 bits |
| `gprN:32` | 0–31 | **Zero-extend:** pone a cero los bits 32–63 |
| `gprN:16` | 0–15 | **Merge:** conserva los bits 16–63 |
| `gprN:8` | 0–7 | **Merge:** conserva los bits 8–63 |
| `gprN:8..15` | 8–15 | **Merge:** solo existe en `gpr0`–`gpr3` |

**Restricciones de hardware (verificadas por el compilador):**
- `gpr4`–`gpr15` **no** tienen `:8..15` (`FASM3015`).
- `gpr4:8`–`gpr7:8` (`SPL`, `BPL`, `SIL`, `DIL`) exigen prefijo `REX` (`0x40`). Una misma instrucción no puede mezclar `:8..15` (`gpr0`–`gpr3`) con operandos que exijan `REX` (`gpr8`–`gpr15`, `gpr4:8`–`gpr7:8` o un operando de 64 bits) (`FASM3002`).
- `gpr4` (RSP) no puede usarse como índice en direccionamiento indexado (`FASM4003`).
- `gpr5` (RBP) y `gpr13` usados como base sin desplazamiento emiten automáticamente `disp8 = 0`; `gpr12` como base exige el byte SIB correspondiente, gestionado por el codificador.


### 2.3 Registro de Banderas (`frf`)

`frf` representa el registro de banderas de 64 bits (`RFLAGS`) con acceso semántico a cada bit:

| Miembro | bit | Significado físico | Quién lo actualiza |
|---|---|---|---|
| `frf.carry` | 0 | Acarreo / préstamo sin signo (`CF`) | `add`, `sub`, `compare`, `shift*`, `rotate*`, `*bit`, `frf.carry(...)` |
| `frf.parity` | 2 | Paridad par del byte bajo (`PF`) | Operaciones ALU estándar |
| `frf.adjust` | 4 | Acarreo auxiliar BCD (`AF`) | `add`, `sub`, `compare` |
| `frf.zero` | 6 | Resultado igual a cero (`ZF`) | Casi toda la ALU, `compare`, `test` |
| `frf.interrupt` | 9 | Habilitación de interrupciones (`IF`) | `frf.interrupt(1 \| 0)` |
| `frf.direction` | 10 | Dirección de bloques (`DF`: 0=adelante, 1=atrás) | `frf.direction(1 \| 0)` |
| `frf.overflow` | 11 | Desbordamiento con signo (`OF`) | `add`, `sub`, `compare`, `multiply` |

**Manipulación directa de banderas:**

```fasm
frf.carry(1)        // STC — CF = 1
frf.carry(0)        // CLC — CF = 0
frf.carry(not)      // CMC — CF = !CF
frf.direction(0)    // CLD — DF = 0 (ascendente)
frf.direction(1)    // STD — DF = 1 (descendente)
frf.interrupt(0)    // CLI — IF = 0 (deshabilita interrupciones en bare metal)
frf.interrupt(1)    // STI — IF = 1 (habilita interrupciones)
```

> **Nota:** Solo `frf.carry`, `frf.direction` y `frf.interrupt` admiten escritura directa, porque son las únicas banderas con instrucción x64 para fijar su estado. `frf.sign` no se expone como miembro legible; las operaciones ALU y `negate` siguen actualizando físicamente `SF` y `OF` en `RFLAGS`, pero no hay saltos condicionales con signo (ver §5.5).


### 2.4 Puntero de Instrucción (`ipr`), Pila (`Stack`), Máquina (`cpu`) y Puertos (`port`)

- **`ipr`:** Puntero de instrucción (`RIP`). No se lee ni escribe con `.copy(...)` (`FASM3060`). Solo cambia mediante `ipr.flow*` y se puede obtener su dirección actual con `gpr0.copy(ipr.current)` (`LEA RAX, [RIP]`).
- **`Stack`:** Unidad virtual sobre `gpr4` (RSP) y la pila de memoria. Crece hacia abajo. Debe estar alineada a **16 bytes** en el momento de ejecutar `ipr.flowCall(...)`.
- **`cpu`:** Unidad física para instrucciones sin receptor de registro (`cpu.noOperation()`, `cpu.pause()`, `cpu.halt()`).
- **`port`:** Puertos de E/S hardware de 16 bits con catálogo tipado por ancho en el núcleo: puertos de **1 byte** (`byte:1`, `0x00`–`0xFF`: `port.pic1`, `port.pic1Data`, `port.pitChannel0`, `port.pitCommand`, `port.ps2Data`, `port.ps2Status`, `port.cmosAddr`, `port.cmosData`, `port.postDebug`, `port.pic2`, `port.pic2Data`) y de **2 bytes** (`byte:2`, `0x0100`–`0xFFFF`: `port.com1` `0x03F8`, `port.com2` `0x02F8`). No se declaran en `.data`. La E/S explícita usa `port.outputIO(address <direccion> value gpr0:8|16|32)` (`OUT`) y `port.inputIO(address <direccion> into gpr0:8|16|32)` (`IN`); la dirección del puerto se carga de forma explícita con `gpr2.copy(port.X)` (`proposal-0038`). Un puerto fuera del catálogo como `port.com3` produce `FASM2013`; la forma retirada `Port[...]` produce `FASM3026` y las formas antiguas `port.X.copy(...)` / `gpr0:N.copy(port.X)` producen `FASM3012`.


## 3. Modos de Direccionamiento x64

| Modo | Sintaxis FluentASM | Significado |
|---|---|---|
| Contenido de símbolo de `.data` | `numA.value` | Contenido completo de `numA` (RIP-relativo); requiere capacidad de 1, 2, 4 u 8 bytes |
| Posición de símbolo de `.data` | `signos:0.value` | 1 byte en la posición 0 de `signos` (RIP-relativo) |
| Rango de símbolo de `.data` | `signos:0..1.value` | 2 bytes en posiciones inclusivas 0..1 de `signos` |
| Fuente dimensionada de `.data` | `byte:1 signos:0.value` | Lee 1 byte desde el inicio indicado y lo usa en el destino |
| Valor de registro dimensionado | `byte:8 gpr3` | 8 bytes del valor de `gpr3` (no desreferencia `gpr3`) |
| Capacidad declarada | `numA.value.length` | Constante de compilación con los bytes declarados en `.data` |
| Dirección efectiva | `gpr0.copy(numA.address)` | Carga la dirección del símbolo (`LEA` RIP-relativo), no su contenido |
| Memoria directa/indirecta con corchetes | `[numA]`, `byte:8 [gpr3]`, `[gpr5 - 16]`, `[gpr3 + gpr1*4]` | **Retirado** (`FASM3026`); la escritura a memoria/pila con corchetes queda fuera de alcance |

**Reglas:**
1. Las posiciones `símbolo:pos` seleccionan 1 byte; los rangos `símbolo:a..b` son inclusivos (como `gpr0:8..15`). Posición o rango fuera de la capacidad declarada producen `FASM3027`.
2. `.value` completo, una posición o un rango deben ocupar 1, 2, 4 u 8 bytes; en caso contrario usa `byte:N` o selecciona otra posición/rango. `byte:N` indica cuántos bytes se leen del origen y se usan en el destino (`byte:1`, `byte:2`, `byte:4`, `byte:8`).
3. `.address`, `.value`, `.value.length` y las posiciones solo son válidos como fuente directa de `copy`; no se usan como receptor ni en otros verbos. Los registros solo tienen valor: no admiten `.value`/`.address`.
4. No existe copia directa memoria → memoria con `.copy(...)` (`FASM4026`); debe pasar por un `gpr`. Todo direccionamiento a símbolos es **relativo a `ipr`** (código independiente de posición, PIC).


## 4. Convención de Llamadas x64 *Bare Metal* (Fase 1)

### 4.1 Mapeo de registros y contratos

| Rol | Registro | Notas |
|---|---|---|
| Entrada 1 (`arg1`) | `gpr1` | Alias directo en `d.run((arg1<byte:8>, ...) -> ...)` |
| Entrada 2 (`arg2`) | `gpr2` | Alias directo |
| Entrada 3 (`arg3`) | `gpr8` | Alias directo |
| Entrada 4 (`arg4`) | `gpr9` | Alias directo |
| Salida (`d.returns`) | `gpr0` | Valor devuelto |
| Volátiles | `gpr0`, `gpr1`, `gpr2`, `gpr8`–`gpr11` | Pueden cambiar dentro de una rutina llamada |
| Preservados | `gpr3`, `gpr5`–`gpr7`, `gpr12`–`gpr15` | Si una rutina los usa, debe guardarlos en `Stack` y restaurarlos |
| Pila (`Stack`) | `gpr4` | Alineada a 16 bytes antes de `ipr.flowCall(...)` |

### 4.2 Seguridad Tipo 1 en llamadas

- En `ipr.flowCall(c -> c.target(sumar).inputs(gpr1, gpr2).output(gpr0))`:
  1. El compilador verifica que `gpr1` y `gpr2` tengan datos válidos de ancho compatible antes de la llamada.
  2. El compilador verifica que `.output(gpr0)` coincida con `d.returns(gpr0)` de `sumar`.
  3. Al regresar de `flowCall`, `gpr1` y `gpr2` quedan **invalidados lógicamente** en el análisis del compilador (no se genera ninguna instrucción extra); intentar leerlos sin volver a cargarlos produce error `FASM5003`.
- Toda rutina termina explícitamente con `ipr.flowStackJump()` (`RET`) o `cpu.halt()` (`HLT`).


## 5. Catálogo Mínimo Viable x64 (Fase 1)

La columna **Flags** usa: `●` actualizado por la instrucción, `—` intacto, `?` indefinido.

### 5.1 Transferencia y Memoria

| Verbo | Sintaxis | Instrucción x64 | Flags | Notas |
|---|---|---|---|---|
| `copy` | `gpr0.copy(gpr1)` | `MOV r64, r/m64` (`48 89 /r` / `48 8B /r`) | — | Copia con el ancho de la porción (`:32`/`:16`/`:8`/`:8..15`); si la fuente es más angosta que el destino, rellena con ceros |
| `copy` | `gpr0.copy(numA.value)` | `MOV r64, [rip+d32]` (`48 8B 05 ...`) | — | Carga desde símbolo de `.data` con la capacidad del símbolo como ancho de fuente |
| `copy` | `gpr0.copy(signos:0..1.value)` / `gpr0.copy(byte:1 signos:0.value)` | `MOV r64, [rip+d32]` / `MOVZX` | — | Posición/rango inclusivo o fuente dimensionada `byte:N` (cuántos bytes se leen del origen) |
| `copy` | `gpr0.copy(numA.value.length)` | `MOV r32/r64, imm` (`B8+rd` / `C7 /0`) | — | Capacidad declarada del símbolo como constante; no trunca (`FASM3022` si no cabe) |
| `copy` | `gpr0.copy(numA.address)` | `LEA r64, [rip+d32]` (`48 8D 05 ...`) | — | Dirección RIP-relativa del símbolo; sustituye al retirado `loadAddress` |
| `copy` | `gpr0.copy(byte:8 gpr3)` | `MOV r64, r64` (`48 8B /r`) | — | Lee 8 bytes del valor del registro `gpr3` (no lo desreferencia); `byte:1`/`2`/`4` seleccionan `:8`/`:16`/`:32` |
| `copy(defaultValue)` | `gpr0.copy(defaultValue)` | `XOR r32, r32` (`31 C0+rd`) | ● `ZF=1,CF=0,OF=0` | Estado limpio a cero sin literal duro |
| `copy` | `gpr0.copy(byte:1 signos:0.value)` / `gpr0.copy(gpr1:8)` | `MOVZX r64, r/m8` (`48 0F B6 /r`) o `r/m16` (`48 0F B7 /r`) | — | Fuente más angosta que el destino: extensión con ceros (8→16/32/64 y 16→32/64) |
| `copy` | `gpr0.copy(gpr1:32)` / `gpr0.copy(y.value)` (`byte:4`) | `MOV r32, r/m32` (`8B /r`) | — | 32→64: la arquitectura x64 ya pone a cero los 32 bits superiores |
| `exchange` | `gpr0.exchange(gpr1)` | `XCHG r/m64, r64` (`48 87 /r`) | — | Intercambia valores (la forma con memoria con corchetes está retirada) |
| `conditionalCopy` | `gpr0.conditionalCopy(gpr1 if frf.equal)` | `CMOVcc r64, r/m64` (`48 0F 4x /r`) | — | Copia solo si la condición es cierta |
| `copyBlock` | *(retirado en Fase 1)* | `MOV ECX, N; REP MOVSB` (`F3 A4`) | — | Su sintaxis con corchetes está retirada (`FASM3026`); la escritura a memoria queda fuera de alcance |
| `fillBlock` | *(retirado en Fase 1)* | `MOV ECX, N; REP STOSB` (`F3 AA`) | — | Su sintaxis con corchetes está retirada (`FASM3026`); la escritura a memoria queda fuera de alcance |

### 5.2 Aritmética Entera

| Verbo | Sintaxis | Instrucción x64 | Flags | Notas |
|---|---|---|---|---|
| `add` | `(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2)` | `ADD r/m, r` o `ADD r/m, inm` (`/0`) | ● `CF,OF,SF,ZF,AF,PF` | Unifica `ADD` con todos los anchos e inmediatos; ver subtablas de codificación |
| `add` | `(dst; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(op1 plus op2 plus frf.carry)` | `ADC r/m, r` o `ADC r/m, inm` (`/2`) | ● `CF,OF,SF,ZF,AF,PF` | Lee `frf.carry` explícitamente (`FASM4012` si está indefinida); `defaultValue` solo aquí (`ADC r, 0`) |
| `sub` | `gpr0.sub(gpr1)` | `SUB r/m64, r64` (`48 29 /r`) | ● `CF,OF,SF,ZF,AF,PF` | Resta |
| `subWithBorrow` | `gpr0.subWithBorrow(gpr1)` | `SBB r/m64, r64` (`48 19 /r`) | ● `CF,OF,SF,ZF,AF,PF` | Resta incluyendo préstamo `frf.carry` |
| `increment` | `gpr0.increment()` | `INC r/m64` (`48 FF /0`) | ● `OF,SF,ZF,AF,PF` (`CF` —) | Suma 1; **no** altera `frf.carry` |
| `decrement` | `gpr0.decrement()` | `DEC r/m64` (`48 FF /1`) | ● `OF,SF,ZF,AF,PF` (`CF` —) | Resta 1; **no** altera `frf.carry` |
| `negate` | `gpr0.negate()` | `NEG r/m64` (`48 F7 /3`) | ● `CF,OF,SF,ZF,AF,PF` | Complemento a dos (`-x`) |
| `multiply` | `(gpr2;gpr0).multiply(gpr3)` | `MUL r/m64` (`48 F7 /4`) | ● `CF,OF` (`?` resto) | `gpr2:gpr0 = gpr0 × gpr3` (128 bits sin signo); la fuente es de 64 bits |
| `divide` | `(gpr2;gpr0).divide(gpr3)` | `DIV r/m64` (`48 F7 /6`) | `?` todos | Divide `gpr2:gpr0 / gpr3` → `gpr0`=cociente, `gpr2`=resto; la fuente es de 64 bits |
| `compare` | `(frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(op1 with op2)` | `CMP r/m, r` (`38`, `66 39`, `39`, `48 39` `/r`) | ● `CF,OF,SF,ZF,AF,PF` | Resta interna `op1 - op2` sin escribir destino; ver subtabla de anchos |

Codificación determinista de `compare` por ancho (siempre `CMP r/m, r`: `op1` en `ModRM.rm` y `op2` en `ModRM.reg`, de modo que la resta física es exactamente `op1 - op2`):

| Ancho | Forma | Opcode | Ejemplo | Bytes |
|---|---|---|---|---|
| 8 bits | `compare(gpr0:8 with gpr1:8)` | `38 /r` | `CMP AL, CL` | `38 C8` |
| 8 bits altos | `compare(gpr0:8..15 with gpr1:8..15)` | `38 /r` | `CMP AH, CH` | `38 EC` |
| 8 bits con REX | `compare(gpr8:8 with gpr4:8)` | `REX 38 /r` | `CMP R8B, SPL` | `41 38 E0` |
| 16 bits | `compare(gpr0:16 with gpr1:16)` | `66 39 /r` | `CMP AX, CX` | `66 39 C8` |
| 32 bits | `compare(gpr0:32 with gpr1:32)` | `39 /r` | `CMP EAX, ECX` | `39 C8` |
| 64 bits | `compare(gpr1 with gpr2)` | `48 39 /r` | `CMP RCX, RDX` | `48 39 D1` |

> `compare` no admite auto-comparación útil (`CMP r, r` siempre produce `ZF=1, CF=0, OF=0, PF=1, AF=0`): para comprobar si un registro vale cero se mantiene `test(gprN)` (además más corta: `48 85 C0` frente a `48 83 F8 00`). Tampoco admite inmediatos, `defaultValue`, `bit:N` ni lectura directa de `.data` (`limite.value` solo es fuente de `copy`). `CMP` actualiza físicamente `SF` en `RFLAGS`, pero `frf.sign` no se expone y no hay saltos con signo (`JL`/`JG`): las condiciones válidas tras `compare` siguen siendo `equal`, `notEqual`, `below`, `belowOrEqual`, `above`, `aboveOrEqual`, `zero`, `carry`, `overflow` y `parity`.

Codificación determinista de `add` (Decisión 0047): una misma rutina parametrizada emite `ADD` (`/0`, base `0x00`/`0x04`) o `ADC` (`/2`, base `0x10`/`0x14`) siempre en la forma más corta. El receptor declara `dst` y las cinco banderas; en x64 `op1` debe coincidir exactamente con `dst` y `gpr4` (`Stack`) está reservado a `Stack.reserve`/`Stack.release` (`FASM4001`). `:32` pone a cero los 32 bits `MSB` (`32..63`); `:16`, `:8` y `:8..15` preservan los bits superiores (*merge*).

| Ancho | Ejemplo (`ADD`; `ADC` suma `0x10` al opcode base y `plus frf.carry`) | `ADD` | `ADC` |
|---|---|---|---|
| 64 bits | `add(gpr0 plus gpr1)` | `48 01 C8` | `48 11 C8` |
| 32 bits | `add(gpr0:32 plus gpr1:32)` | `01 C8` | `11 C8` |
| 16 bits | `add(gpr0:16 plus gpr1:16)` | `66 01 C8` | `66 11 C8` |
| 8 bits | `add(gpr0:8 plus gpr1:8)` | `00 C8` | `10 C8` |
| 8 bits altos | `add(gpr0:8..15 plus gpr1:8..15)` | `00 EC` | `10 EC` |
| 8 bits con `REX` | `add(gpr8:8 plus gpr4:8)` | `41 00 E0` | `41 10 E0` |

| Destino | Rango válido (`0` solo `ADC`) | Forma más corta `ADD` | Forma más corta `ADC` | Fuera de rango |
|---|---|---|---|---|
| `:64` | `1..127` | `48 83 /0 ib` (4 B) | `48 83 /2 ib` (4 B) | `FASM3024` |
| `gpr0` (`:64`) | `128..2_147_483_647` | `48 05 id` (6 B) | `48 15 id` (6 B) | `>= 2_147_483_648` → `FASM3024` |
| `gpr1..15` (`:64`) | `128..2_147_483_647` | `48 81 /0 id` (7–8 B) | `48 81 /2 id` (7–8 B) | `>= 2_147_483_648` → `FASM3024` |
| `:32` | `1..127` | `83 /0 ib` (3–4 B) | `83 /2 ib` (3–4 B) | `FASM3024` |
| `gpr0:32` | `128..4_294_967_295` | `05 id` (5 B) | `15 id` (5 B) | `> 4_294_967_295` → `FASM3024` |
| `gpr1..15:32` | `128..4_294_967_295` | `81 /0 id` (6–7 B) | `81 /2 id` (6–7 B) | `> 4_294_967_295` → `FASM3024` |
| `:16` | `1..127` | `66 83 /0 ib` (4–5 B) | `66 83 /2 ib` (4–5 B) | `FASM3024` |
| `gpr0:16` | `128..65_535` | `66 05 iw` (4 B) | `66 15 iw` (4 B) | `> 65_535` → `FASM3024` |
| `gpr1..15:16` | `128..65_535` | `66 81 /0 iw` (5–6 B) | `66 81 /2 iw` (5–6 B) | `> 65_535` → `FASM3024` |
| `gpr0:8` | `1..255` | `04 ib` (2 B) | `14 ib` (2 B) | `> 255` → `FASM3024` |
| `gpr1..15:8` / `:8..15` | `1..255` | `80 /0 ib` (3–4 B) | `80 /2 ib` (3–4 B) | `> 255` → `FASM3024` |

> `bit:N` se extiende de signo desde el `MSB` del inmediato (`imm8` en `83 /0`/`83 /2`, `imm32` en destinos de 64 bits): por eso en `:64` no se admiten constantes `>= 2_147_483_648` y en `83 /0`/`83 /2` solo se usan valores `1..127`. `símbolo.value.length` aporta la capacidad declarada en bytes. `byte:N` se rechaza (`FASM3020`), `.value`/`.address` siguen reservados a `copy`, `defaultValue` solo es válido en `ADC` (`83 /2 00` / `14 00`) y `:8..15` no se combina con prefijo `REX` (`FASM3002`). El sample `src/FluentASM.Sample/samples/addExplicito.fasm` contrasta byte a byte todas estas formas con NASM.

> **Sin instrucciones con signo:** el catálogo de Fase 1 no expone `IMUL`, `IDIV`, `CQO`, `MOVSX`/`MOVSXD` ni `SAR`, ni comparaciones con signo (`JL`/`JGE`/`JLE`/`JG`). Por eso `multiply` y `divide` son siempre sin signo, usan el par receptor `(gpr2;gpr0)` (alto;bajo) y no existen `multiplyWide`, `divideSigned` ni `signExtend`. `negate` y las operaciones ALU siguen actualizando físicamente `SF` y `OF` en `RFLAGS`, pero `frf.sign` no es una condición legible; solo se ofrecen saltos condicionales de igualdad, acarreo, paridad, desbordamiento (`frf.overflow`) y sus alias sin signo. `copy` es el único verbo de transferencia con cambio de ancho: extiende con ceros cuando la fuente es más angosta (`MOVZX` para 8/16 bits; `MOV r32` para 32→64, porque la arquitectura ya pone a cero los 32 bits altos); `copyUnsigned` se retiró por redundante y no era una operación con signo. Una fuente más ancha que el destino registral o que la capacidad de memoria produce `FASM3022`; nunca se trunca en silencio.

### 5.3 Lógica y Manipulación de Bits

| Verbo | Sintaxis | Instrucción x64 | Flags | Notas |
|---|---|---|---|---|
| `and` | `gpr0.and(gpr1)` | `AND r/m64, r64` (`48 21 /r`) | ● `CF=0,OF=0,SF,ZF,PF` (`? AF`) | AND bit a bit |
| `or` | `gpr0.or(gpr1)` | `OR r/m64, r64` (`48 09 /r`) | ● `CF=0,OF=0,SF,ZF,PF` (`? AF`) | OR bit a bit |
| `xor` | `gpr0.xor(gpr1)` | `XOR r/m64, r64` (`48 31 /r`) | ● `CF=0,OF=0,SF,ZF,PF` (`? AF`) | XOR bit a bit |
| `not` | `gpr0.not()` | `NOT r/m64` (`48 F7 /2`) | — | Invierte todos los bits (`~x`) |
| `test` | `(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(gpr0)` | `TEST r/m64, r64` (`48 85 /r`) | ● `CF=0,OF=0,ZF,PF` (`? AF`) | Auto-prueba; no escribe GPR |
| `test` | `...test(gpr0:8)` / `...test(value gpr0:8 mask gpr1:8)` | `TEST r/m8, r8` (`84 /r`) | ● `CF=0,OF=0,ZF,PF` (`? AF`) | Anchos 8/16/32/64 iguales; `66 85 /r` para 16 bits, `85 /r` para 32 y `48 85 /r` para 64 |
| `test` | `...test(value gpr0:8 mask bit:5)` | `TEST AL, imm8` (`A8 ib`) | ● `CF=0,OF=0,ZF,PF` (`? AF`) | Forma acumulador más corta |
| `test` | `...test(value gpr8:8 mask bit:5)` | `TEST r/m8, imm8` (`41 F6 /0 ib`) | ● `CF=0,OF=0,ZF,PF` (`? AF`) | `F6 /0` para byte; `66 F7 /0 iw` para 16 bits, `F7 /0 id` para 32 bits |
| `test` | `...test(value gpr0:16 mask bit:5)` | `TEST AX, imm16` (`66 A9 iw`) | ● `CF=0,OF=0,ZF,PF` (`? AF`) | Acumulador de 16 bits |
| `test` | `...test(value gpr0:32 mask bit:31)` / `...test(value gpr0 mask bit:31)` | `TEST EAX, imm32` (`A9 id`) | ● `CF=0,OF=0,ZF,PF` (`? AF`) | En 64 bits se omite `REX.W` para que `0x80000000` no se extienda con signo |
| `shiftLeft` | `gpr0.shiftLeft(bit:3)` | `SHL r/m64, imm8` (`48 C1 /4 ib`) | ● `CF,OF,SF,ZF,PF` | Acepta `bit:N` o `gpr1:8` (`D3 /4`) |
| `shiftRightLogical` | `gpr0.shiftRightLogical(bit:3)` | `SHR r/m64, imm8` (`48 C1 /5 ib`) | ● `CF,OF,SF,ZF,PF` | Rellena con ceros (acepta `gpr1:8`) |
| `rotateLeft` | `gpr0.rotateLeft(bit:1)` | `ROL r/m64, 1/imm8` (`48 D1`/`C1 /0`) | ● `CF,OF` | Rotación izquierda |
| `rotateRight` | `gpr0.rotateRight(bit:1)` | `ROR r/m64, 1/imm8` (`48 D1`/`C1 /1`) | ● `CF,OF` | Rotación derecha |
| `testBit` | `gpr0.testBit(bit:7)` | `BT r/m64, imm8` (`48 0F BA /4 ib`) | ● `CF` | Copia el bit a `frf.carry` |
| `setBit` | `gpr0.setBit(bit:7)` | `BTS r/m64, imm8` (`48 0F BA /5 ib`) | ● `CF` | Lee el bit a `CF` y lo pone en `1` |
| `clearBit` | `gpr0.clearBit(bit:7)` | `BTR r/m64, imm8` (`48 0F BA /6 ib`) | ● `CF` | Lee el bit a `CF` y lo pone en `0` |
| `toggleBit` | `gpr0.toggleBit(bit:7)` | `BTC r/m64, imm8` (`48 0F BA /7 ib`) | ● `CF` | Lee el bit a `CF` y lo invierte |
| `bitExtract` | `gpr0.bitExtract<bit:8>(from gpr3 control gpr9)` | `SHRX` + `MOVZX` (VEX `C4 ... F7 /r` + `48 0F B6 /r`) | — | Extrae un campo de `N ∈ {8, 16, 32}` bits de `gpr3` empezando en la posición dinámica de `gpr9` (mod 64); emite `SHRX` (BMI2), siempre disponible en el target estándar |

> **Contrato de `test`:** el receptor obligatorio es `(frf.zero; frf.parity; frf.carry(0); frf.overflow(0))`. `test(gprN)` codifica `TEST r/m, r` con el mismo operando en ambos campos; la forma de máscara admite `value <gpr> mask <gpr>` de ancho idéntico o `mask bit:N`. Para `gpr0` se priorizan `A8 ib`/`66 A9 iw`/`A9 id`; el resto usa `F6 /0` o `F7 /0`. En un GPR de 64 bits, `bit:0..30` usa el inmediato sign-extendible de 32 bits; `bit:31` usa la forma equivalente de 32 bits sin `REX.W`, y `bit:32..63` se rechaza con `FASM3024` (usa `testBit` o una máscara cargada en otro registro). `TEST` no escribe ningún GPR; define `ZF`/`PF`, pone `CF`/`OF` a cero y deja `AF` indefinida. `gprN.test(...)` se retiró (`FASM3012`).

> **`bitExtract` — extracción de bits con posición dinámica.** `destino.bitExtract<bit:N>(from origen control posicion)` copia al destino un campo de `N` bits del origen empezando en la posición (en bits) que indica el registro `posicion`; el destino recibe los `N` bits extraídos y **ceros en el resto**, y `origen`/`posicion` no cambian. Los tres operandos deben ser registros completos `gpr0`–`gpr15` (`FASM4001` si llevan porción `:`); `N` solo puede ser `bit:8`, `bit:16` o `bit:32` (`FASM3024` en otro caso). La CPU usa los 6 bits bajos de la posición (envuelve mod 64): un campo que cruce el bit 63 se rellena con ceros, y esa posición dinámica es responsabilidad del programador (Seguridad Tipo 1, no proable estáticamente). `control` sustituye al nombre original `start` (Decisión 0039); usar `start` produce un diagnóstico dedicado.
>
> La codificación es una secuencia fija de dos instrucciones: `SHRX destino, origen, posicion` (`VEX.LZ.F2.0F38.W1 F7 /r`, BMI2) seguida del zero-extend unificado del destino (`MOVZX r64, r8` para `bit:8`, `MOVZX r64, r16` para `bit:16` o `MOV r32, r32` para `bit:32`, que ya pone a cero los 32 bits altos). `frf` no cambia.
>
> **ISA completa por defecto (Decisión 0039):** el compilador asume siempre el nivel de características más completo (equivalente a QEMU `-cpu max`); el descriptor de CPU en `.fproj` (claves `cpu`/`features` de la Decisión 0037) se retiró y `bitExtract` no requiere declaración alguna. La autoridad sigue siendo la especificación de la arquitectura y QEMU se lanza con `-cpu max` como entorno de pruebas (fuente única: `QemuRuntime`).

### 5.4 Pila (`Stack`)

| Verbo | Sintaxis | Instrucción x64 | Notas |
|---|---|---|---|
| `Stack.push` | `Stack.push(gpr0)` | `PUSH r64` (`50+rd`) | `gpr4 -= 8; [gpr4] = gpr0` |
| `pop(Stack)` | `gpr0.pop(Stack)` | `POP r64` (`58+rd`) | `gpr0 = [gpr4]; gpr4 += 8` |
| `Stack.push(frf)` | `Stack.push(frf)` | `PUSHFQ` (`9C`) | Guarda banderas de 64 bits en la pila |
| `frf.pop(Stack)` | `frf.pop(Stack)` | `POPFQ` (`9D`) | Restaura banderas de 64 bits desde la pila |
| `Stack.reserve` | `Stack.reserve(byte:16)` | `SUB RSP, imm` (`48 83 /5 ib`) | Reserva espacio alineado; modifica `frf` |
| `Stack.release` | `Stack.release(byte:16)` | `ADD RSP, imm` (`48 83 /0 ib`) | Libera espacio reservado; modifica `frf` |

> **Banderas y `MSB` de `Stack` (Decisión 0047):** `SUB`/`ADD RSP, imm` ejecutan instrucciones aritméticas reales que sobrescriben `ZF`, `CF`, `OF`, `PF` y `AF` (y actualizan `SF` físicamente), sin preservar las banderas previas. El analizador Tipo 1 deja esas banderas **indefinidas** tras `Stack.reserve`/`Stack.release`, de modo que un salto condicional o un `plus frf.carry` que lea un estado anterior al ajuste de pila emite `FASM4012`: debe existir una nueva definición explícita (p. ej. `add`, `compare` o `test`) antes de consultarlas. Por el mismo motivo, `gpr4` y sus porciones nunca se admiten como destino de `add` (`FASM4001`): `:32` truncaría los 32 bits `MSB` de `RSP` y `:16`/`:8` romperían la alineación de 16 bytes requerida por `ipr.flowCall(...)`.

### 5.5 Control de Flujo (`ipr`) y las 16 Condiciones (`frf`)

| Verbo | Sintaxis | Instrucción x64 | Notas |
|---|---|---|---|
| `flowJump` | `ipr.flowJump(@lbl)` | `JMP rel8/rel32` (`EB`/`E9`) | Salto incondicional relativo |
| `flowJump` | `ipr.flowJump(gpr0)` | `JMP r64` (`FF /4`) | Salto indirecto |
| `flowJump` | `ipr.flowJump(@lbl if cond)` | `Jcc rel8/rel32` (`7x`/`0F 8x`) | Salto condicional (10 formas abajo) |
| `flowCall` | `ipr.flowCall(c -> ...)` / `ipr.flowCall(r)` | `CALL rel32` (`E8 cd`) | Llamada con contrato visible o simple |
| `flowCall` | `ipr.flowCall(gpr0)` | `CALL r64` (`FF /2`) | Llamada indirecta |
| `flowStackJump` | `ipr.flowStackJump()` | `RET` (`C3`) | Extrae dirección de `Stack` y salta |
| `flowLoop` | `(ipr; gpr1.decrement).flowLoop(@lbl)` | `LOOP rel8` con `REX.W` (`48 E2 cb`) | `gpr1--` (64 bits); si `gpr1 != 0`, salta (**no** toca flags). La tupla declara el efecto real sobre el contador completo `gpr1` (`gpr1` o `gpr1:64`) |

**Las 10 formas condicionales válidas (físicas y alias legibles equivalentes):**

`flowLoop` **exige** la tupla de efectos `(ipr; gpr1.decrement)` como receptor; `ipr.flowLoop(@lbl)` y las anotaciones que el verbo no realiza (por ejemplo `(ipr; gpr2.increment)`) se rechazan con `FASM4001`. `gpr1` debe estar cargado antes del bucle (`FASM5006` si no lo está) y queda marcado como modificado tras el bucle; si venía invalidado por un `ipr.flowCall(...)`, la lectura se rechaza con `FASM5003`.

| Forma física (`frf`) | Alias legible | Instrucción x64 | Bits evaluados |
|---|---|---|---|
| `frf.zero` | `frf.equal` | `JE` / `JZ` (`74` / `0F 84`) | `ZF = 1` |
| `not frf.zero` | `frf.notEqual` | `JNE` / `JNZ` (`75` / `0F 85`) | `ZF = 0` |
| `frf.carry` | `frf.below` | `JC` / `JB` (`72` / `0F 82`) | `CF = 1` |
| `not frf.carry` | `frf.aboveOrEqual` | `JNC` / `JAE` (`73` / `0F 83`) | `CF = 0` |
| `frf.overflow` | — | `JO` (`70` / `0F 80`) | `OF = 1` |
| `not frf.overflow` | — | `JNO` (`71` / `0F 81`) | `OF = 0` |
| `frf.parity` | — | `JP` (`7A` / `0F 8A`) | `PF = 1` |
| `not frf.parity` | — | `JNP` (`7B` / `0F 8B`) | `PF = 0` |
| `frf.carry or frf.zero` | `frf.belowOrEqual` | `JBE` (`76` / `0F 86`) | `CF = 1 o ZF = 1` |
| `not frf.carry and not frf.zero` | `frf.above` | `JA` (`77` / `0F 87`) | `CF = 0 y ZF = 0` |

### 5.6 Control *Bare Metal* y Puertos (`cpu`, `port`)

| Verbo | Sintaxis | Instrucción x64 | Notas |
|---|---|---|---|
| `cpu.noOperation()` | `cpu.noOperation()` | `NOP` (`90`) | No altera estado |
| `cpu.pause()` | `cpu.pause()` | `PAUSE` (`F3 90`) | Espera eficiente en bucles |
| `cpu.halt()` | `cpu.halt()` | `HLT` (`F4`) | Detiene la CPU hasta interrupción |
| `outputIO` | `port.outputIO(address <direccion> value gpr0:8\|16\|32)` | `OUT` (`E4`–`E7`/`EC`–`EF`, `0x66` en `:16`) | Escritura explícita a puerto: **una única instrucción**, sin `MOV DX` oculto. `address` solo admite `gpr2:16` (DX) o puertos de 1 byte (`imm8`); `value` solo admite `gpr0:8` (`AL`), `gpr0:16` (`AX`) o `gpr0:32` (`EAX`). No modifica `frf` ni `gpr2` |
| `inputIO` | `port.inputIO(address <direccion> into gpr0:8\|16\|32)` | `IN` (`E4`–`E7`/`EC`–`EF`, `0x66` en `:16`) | Lectura explícita de puerto: el acumulador indicado queda **escrito** con el dato leído (`gpr0:32` cero-extiende; `:8`/`:16` hacen *merge*). Mismas reglas de `address` y que no modifica `frf` ni `gpr2` |
| `copy` | `gpr2.copy(port.com1)` | `MOV rN32, imm32` (`B8+rd`, cero-extiende a 64) | Carga explícita de la **dirección** del puerto en un registro: `gprN`, `gprN:32`, `gprN:16` (`66 B8+rd imm16`) o `gprN:8` (solo puertos de 1 byte). Un puerto de 2 bytes en `:8` produce `FASM3022`; un receptor que no sea `gpr` produce `FASM4001` |

> **Cláusulas contextuales (`proposal-0038`, Decisión 0038):** `address`, `value` e `into` son palabras clave contextuales reconocidas solo dentro de `port.outputIO(...)`/`port.inputIO(...)`, en orden obligatorio (`address` primero; `value`/`into` después).
>
> **Dirección según ancho físico:** los puertos de 1 byte (`0x00`–`0xFF`) caben en el inmediato `imm8` y admiten `address` directo sin tocar `gpr2`; los de 2 bytes (`0x0100`–`0xFFFF`, como `port.com1`/`port.com2`) solo se direccionan con `DX`: pasarlos directos a `address` produce `FASM4001` con sugerencia de `gpr2.copy(port.X)` + `address gpr2:16`. `address gpr2:16` exige `gpr2` cargado (`FASM5006`) y no invalidado por `ipr.flowCall(...)` (`FASM5003`).
>
> **Codificación exacta** (una instrucción por sentencia, contrastada byte a byte):
>
> | Sintaxis | Instrucción | Bytes |
> |---|---|---|
> | `port.outputIO(address port.<1B> value gpr0:8)` | `OUT imm8, AL` | `E6 ib` |
> | `port.outputIO(address port.<1B> value gpr0:16)` | `OUT imm8, AX` | `66 E7 ib` |
> | `port.outputIO(address port.<1B> value gpr0:32)` | `OUT imm8, EAX` | `E7 ib` |
> | `port.outputIO(address gpr2:16 value gpr0:8)` | `OUT DX, AL` | `EE` |
> | `port.outputIO(address gpr2:16 value gpr0:16)` | `OUT DX, AX` | `66 EF` |
> | `port.outputIO(address gpr2:16 value gpr0:32)` | `OUT DX, EAX` | `EF` |
> | `port.inputIO(address port.<1B> into gpr0:8)` | `IN AL, imm8` | `E4 ib` |
> | `port.inputIO(address port.<1B> into gpr0:16)` | `IN AX, imm8` | `66 E5 ib` |
> | `port.inputIO(address port.<1B> into gpr0:32)` | `IN EAX, imm8` | `E5 ib` |
> | `port.inputIO(address gpr2:16 into gpr0:8)` | `IN AL, DX` | `EC` |
> | `port.inputIO(address gpr2:16 into gpr0:16)` | `IN AX, DX` | `66 ED` |
> | `port.inputIO(address gpr2:16 into gpr0:32)` | `IN EAX, DX` | `ED` |
>
> Para la carga explícita: `gpr2.copy(port.com1)` emite `BA F8 03 00 00` (`MOV edx, 0x03F8`) y `gpr2:16.copy(port.com1)` emite `66 BA F8 03` (`MOV dx, 0x03F8`).
>
> **Formas retiradas (`FASM3012`):** `port.com1.copy(gpr0:8)` y `gpr0:8.copy(port.com1)` ocultaban un `MOV DX, 0x03F8` antes de cada `OUT`/`IN` (pisando `gpr2` —origen de la advertencia `FASM4028`, ahora retirada— y repitiéndolo en cada iteración de bucle). La migración canónica es `gpr2.copy(port.X)` una sola vez + `port.outputIO`/`port.inputIO` con `address gpr2:16`.
>
> **Portabilidad (Decisión 0024):** `outputIO`/`inputIO` son verbos específicos de x64 (E/S por bus de puertos). En arquitecturas sin espacio de puertos I/O el descriptor por arquitectura del futuro los rechazará sin emulación silenciosa; la Fase 1 solo admite `x64`.


## 6. Reglas de Codificación y Salida `.x64` (Fase 1)

1. **Forma más corta determinista:** para los mismos operandos, el codificador produce siempre exactamente los mismos bytes, eligiendo `rel8` antes que `rel32` y `disp8` antes que `disp32`.
2. **Relajación de saltos:** todos los saltos inician estimados como cortos (`rel8`) y se promueven a cercanos (`rel32`) iterativamente hasta convergencia cuando el desplazamiento supera `-128..127`.
3. **Prefijo `REX`:** se emite solo cuando es obligatorio (operandos de 64 bits, registros `gpr8`–`gpr15`, o `gpr4:8`–`gpr7:8`). `gpr0:8..15`–`gpr3:8..15` nunca puede coexistir con un prefijo `REX` (`FASM3002`).
4. **Imagen plana `.x64`:** bytes puros sin cabecera PE/ELF ni metadatos, código independiente de posición (PIC).
   - **Entrada en el offset 0:** la rutina configurada como `entryPoint` se emite primero; las demás conservan el orden de declaración. No se inserta ningún salto inicial.
   - **Secciones contiguas:** `.execute` ocupa `[0, ExecuteSize)` y `.data` empieza exactamente en `ExecuteSize`. No hay alineación fija a 16 bytes ni relleno `0x90` entre secciones.
   - **Datos empaquetados:** los símbolos de `.data` se escriben en orden de declaración, sin alineación individual. Una alineación por dato solo se añadirá si una necesidad de rendimiento demostrada lo justifica.
   - **Sin metadatos:** el binario no contiene tabla de secciones, índice, símbolos ni mapa. La CPU solo necesita instrucciones y datos; las referencias ya están resueltas en los propios bytes.
   - **Mapa externo:** `ImageMap` / `--map` describe la imagen para auditoría. Su tamaño total coincide con el fichero, la suma de secciones es exactamente ese tamaño, las secciones son contiguas y la entrada aparece en el offset `0`.
5. **Ejecución de prueba:** mediante arrancador de FluentASM en memoria o imagen cargada en QEMU *bare metal*.


## 7. Ejemplos Completos de Fase 1

### 7.1 Llamada entre rutinas (`miCalculadoraCli`)

```fasm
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

### 7.2 Bucle ascendente con `defaultValue` y salto condicional

```fasm
bucleDemo
    .data(dt -> {
        dt.define<byte:8>(d -> d.id(limite).value(5))
    })
    .execute(ex -> {
        ex.routines(rt -> {

            rt.define(d -> {
                d.id(main)
                d.returns(gpr0)
                d.run(() -> {
                    gpr0.copy(defaultValue)       // acumulador = 0
                    gpr1.copy(defaultValue)       // contador = 0
                    gpr2.copy(limite.value)       // límite = 5
                @ciclo:
                    (gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus gpr1)
                    gpr1.increment()
                    (frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).compare(gpr1 with gpr2)
                    ipr.flowJump(@ciclo if frf.below)
                    ipr.flowStackJump()           // devuelve 0+1+2+3+4 = 10 en gpr0
                })
            })

        })
    })
    .initialize()
```

### 7.3 Salida directa *bare metal* por puerto serie (QEMU COM1)

```fasm
serialBareMetal
    .data(dt -> {
        dt.define<byte:1>(d -> d.id(letra).value("A"))
    })
    .execute(ex -> {
        ex.routines(rt -> {

            rt.define(d -> {
                d.id(main)
                d.run(() -> {
                    frf.interrupt(0)                    // desactiva interrupciones al iniciar
                    gpr2.copy(port.com1)                // DX = 0x03F8 (carga explícita de la dirección)
                    gpr0:8.copy(letra.value)            // gpr0:8 (AL) = 'A'
                    port.outputIO(address gpr2:16 value gpr0:8) // OUT DX, AL (EE); no pisa gpr2 ni frf
                    cpu.halt()                          // detiene la CPU limpiamente
                })
            })

        })
    })
    .initialize()
```

### 7.4 Porciones y par de división

```fasm
// Fragmento representativo: impresión de los dos dígitos decimales de 30.
gpr2.copy(defaultValue)              // RDX = 0 (parte alta del dividendo)
(gpr2;gpr0).divide(gpr3)             // gpr2:gpr0 / gpr3 -> gpr0 = cociente, gpr2 = resto
Stack.push(gpr2)                     // guarda el resto
gpr3.copy(asciiCero.value)
(gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus gpr3)
gpr2.copy(port.com1)                 // DX = 0x03F8 (dirección del puerto)
port.outputIO(address gpr2:16 value gpr0:8) // imprime el dígito del cociente
gpr2.pop(Stack)
gpr0.copy(gpr2)
gpr3.copy(asciiCero.value)
(gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus gpr3)
gpr2.copy(port.com1)                 // gpr2 se usó como resto: se recarga la dirección
port.outputIO(address gpr2:16 value gpr0:8) // imprime el dígito del resto
```

### 7.5 Bucle con contador completo (`flowLoop`)

```fasm
bucleLoop
    .data(dt -> {
        dt.define<byte:8>(d -> d.id(limite).value(4))
    })
    .execute(ex -> {
        ex.routines(rt -> {

            rt.define(d -> {
                d.id(main)
                d.returns(gpr0)
                d.run(() -> {
                    gpr0.copy(defaultValue)       // acumulador = 0
                    gpr1.copy(limite.value)       // contador completo = 4
                @ciclo:
                    gpr0.increment()
                    (ipr; gpr1.decrement).flowLoop(@ciclo)
                    ipr.flowStackJump()           // devuelve 4 en gpr0
                })
            })

        })
    })
    .initialize()
```

`(ipr; gpr1.decrement).flowLoop(@ciclo)` emite `48 E2 FA` (`REX.W` + `LOOP rel8`): decrementa `gpr1` completo y salta mientras no sea cero, sin tocar `frf`. `gpr1` debe cargarse antes del bucle (`FASM5006`) y un contador invalidado por `ipr.flowCall(...)` exige recarga (`FASM5003`).

### 7.6 Extracción de bits con `bitExtract` y suma de constante (`add(bit:N)`)

```fasm
bitExtractDemo
    .data(dt -> {
        dt.define<byte:8>(d -> d.id(valor).value(0x1234567890ABCDEF))
    })
    .execute(ex -> {
        ex.routines(rt -> {
            rt.define(d -> {
                d.id(main)
                d.returns(gpr0)
                d.run(() -> {
                    gpr10.copy(valor.value)                        // 0x1234567890ABCDEF
                    gpr9.copy(defaultValue)                        // posición = 0
                    gpr0.bitExtract<bit:8>(from gpr10 control gpr9) // byte bajo = 0xEF, ceros arriba
                    (gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus bit:8) // 0xEF + 8 = 0xF7
                    ipr.flowStackJump()
                })
            })
        })
    })
    .initialize()
```

`gpr0.bitExtract<bit:8>(from gpr10 control gpr9)` emite `C4 C2 B3 F7 C2` (`SHRX rax, r10, r9`, VEX) seguido de `48 0F B6 C0` (`MOVZX rax, al`): `gpr0` recibe el byte en la posición dinámica de `gpr9` con ceros en los 56 bits altos, y `gpr10` conserva el texto. `(gpr0; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr0 plus bit:8)` emite `48 83 C0 08` (`ADD rax, imm8`): la forma inmediata cierra el hueco de sumar una constante de compilación sin `.data` (los literales en `.execute` son `FASM2007` y `increment()` solo suma 1).

La variante *bare metal* `bitExtractSerial` recorre `"hola"` byte a byte por COM1 (`(gpr9; frf.zero; frf.carry; frf.overflow; frf.parity; frf.adjust).add(gpr9 plus bit:8)` avanza la posición 8 bits por vuelta) sin destruir `gpr3` ni gastar un registro de copia de trabajo: carga `gpr2.copy(port.com1)` una sola vez antes del bucle y emite solo `OUT DX, AL` (`EE`) por vuelta con `port.outputIO(address gpr2:16 value gpr0:8)`; se valida en QEMU con `-cpu max`.


### 7.7 Prueba lógica explícita de cero y máscaras

El sample ejecutable `src/FluentASM.Sample/samples/testExplicito.fasm` cubre auto-pruebas de 8/16/32/64 bits, `gpr0:8..15`, máscara por registro e inmediatos `bit:N`. `FluentASM.Sample` compara la imagen byte a byte; los casos relevantes contrastados con NASM incluyen:

| Forma | Bytes esperados |
|---|---|
| `test(gpr0:8)` | `84 C0` |
| `test(gpr0)` | `48 85 C0` |
| `test(value gpr0:8 mask gpr1:8)` | `84 C8` |
| `test(value gpr0:8 mask bit:5)` | `A8 20` |
| `test(value gpr8:8 mask bit:5)` | `41 F6 C0 20` |
| `test(value gpr0:32 mask bit:31)` / 64-bit `bit:31` | `A9 00 00 00 80` |

## 8. Diagnósticos x64 (Fase 1)

| Código | Situación |
|---|---|
| `FASM2007` | Dato literal prohibido escrito dentro de `.execute(...)` |
| `FASM2013` | Puerto fuera del catálogo (`port.com3`, …) o símbolo desconocido |
| `FASM2021` | Miembro inválido de un símbolo de `.data` (solo `.value`, `.value.length`, `.address`, o antiguo `.length` con sugerencia a `.value.length`) |
| `FASM3002` | Conflicto entre `gpr0:8..15`–`gpr3:8..15` y un operando que exige prefijo `REX` (`gpr8`–`gpr15`, `gpr4:8`–`gpr7:8`, operandos de 64 bits) |
| `FASM3012` | Uso de nombre o verbo legacy prohibido (`GprN`, `Ipr`, `Frf`, `Rax`, `Eax`, `RIP`, `rFlags`, `Mov`, `Ret`, `loadAddress`, las formas de puerto `port.X.copy(...)` / `gpr0:N.copy(port.X)`, `gprN.test(...)`, `gprN.compare(...)`, `gprN.add(...)` y `gprN.addWithCarry(...)`, etc.); para `add`, `test` y `compare` sugiere la tupla canónica de `frf` y explica los efectos reales |
| `FASM3013` | Índice de `gpr` fuera de rango (`gpr0`–`gpr15`) |
| `FASM3014` | Porción inválida (`gpr0:12`, `gpr0:4`), sintaxis antigua con punto (`gpr0.low32`, `gpr0.low8`, ...), miembro de registro (`.value`/`.address`) o `:` aplicado a una unidad que no es `gprN` ni símbolo de `.data` |
| `FASM3015` | Porción `:8..15` usada en `gpr4`–`gpr15` |
| `FASM3020` / `FASM3021` | Mezcla inválida de `bit` y `byte` según el contexto (`byte:N` se rechaza en `add`: usa `bit:N` o `símbolo.value.length`) |
| `FASM3022` | Ancho incompatible entre receptor y fuente, máscaras `value`/`mask` de `test`, operandos `op1`/`op2` de `compare` o los operandos GPR de `add`, o fuente que no cabe en la capacidad de memoria del destino; en `copy`, la fuente más angosta que un registro se extiende con ceros y nunca se trunca |
| `FASM3024` | Magnitud mal formada o fuera de rango: inmediato de `add` igual a `0` en `ADD` o fuera del límite físico del destino (`> 255` en `:8`, `> 65_535` en `:16`, `> 4_294_967_295` en `:32`, `>= 2_147_483_648` en `:64`), `bitExtract<bit:N>` fuera de `8`, `16` o `32`, o `test(mask bit:N)` fuera del ancho/`imm32` representable |
| `FASM3026` | Sintaxis de corchetes `[...]` o `Port[...]` retirada; usar `.value`/`.address`/posición o un puerto con nombre del catálogo (`port.com1`, `port.pic1`, …) |
| `FASM3027` | Posición o rango de un símbolo de `.data` fuera de su capacidad declarada |
| `FASM3060` | Acceso directo inválido a `ipr` con `.copy` |
| `FASM4001` | Verbo no aplicable al receptor, par `(gpr2;gpr0)` ausente/invertido en `multiply`/`divide`, tupla de efectos de `test`, `compare` o `add` distinta de la forma exacta, `compare` sin `op1 with op2`, `add` sin `op1 plus op2 [plus frf.carry]`, `op1 != dst` o `gpr4` en `add`, `defaultValue` sin `plus frf.carry`, miembro de `.data` fuera de `copy`, argumento de verbo inválido, o operandos de `port.outputIO`/`port.inputIO` fuera de su forma |
| `FASM4002` | Escala de direccionamiento inválida (solo 1, 2, 4 u 8) |
| `FASM4003` | `gpr4` usado como índice en direccionamiento SIB |
| `FASM4012` | Lectura de bandera en `frf` dejada indefinida por la instrucción previa, incluido `plus frf.carry` de `add` tras `divide` o tras `Stack.reserve`/`Stack.release` |
| `FASM4022` | `LOOP` de `flowLoop` fuera de `rel8` (`-128..127`), o referencia relativa que no cabe en su hueco |
| `FASM4026` | Copia directa memoria → memoria con `.copy` |
| `FASM5002` / `FASM5003` | Contrato de `ipr.flowCall` incompleto, lectura de entrada invalidada o pila desalineada |
| `FASM5006` | Contador `gpr1` de `flowLoop`, operandos GPR de `test`/`compare`/`add` o dirección/dato de `port.outputIO`/`port.inputIO` usados antes de ser cargados |


## 9. Elementos Diferidos a Fases Posteriores (2+)

Para mantener la Fase 1 enfocada y viable, quedan explícitamente fuera hasta fases siguientes:

| Elemento | Fase prevista | Motivo |
|---|---|---|
| Vectores SIMD (`Simd0`–`Simd31`, SSE/AVX/AVX-512) y máscaras `Krf` | Fase 4 | Unidades vectoriales y reglas VEX/EVEX separadas del núcleo entero |
| Coma flotante x87 (`Xrf0`–`Xrf7`) | Fase 4 | Pila de 80 bits independiente de los `gprN` |
| Registros de sistema y control (`Srf`, `Crf`, `Drf`, `Msr`, `Xcr0`, `Pkru`, `Ssp`) | Fase 2–4 | Paginación, tablas de interrupciones y privilegios de kernel completo |
| Virtualización (`VMX` / `SVM`) y APIC avanzado | Fase 4 | Hipervisores fuera del alcance básico |
| Partes `.bin` componibles (contenedor, exports/imports, reubicaciones) | Fase 4 | Requiere un consumidor real y un formato que conserve información para recomponer y optimizar |
| Comunicación entre binarios cargados por un OS y ejecutables PE/ELF | Fase 5 | Depende de un contrato de carga y de un sistema operativo previo |
| Capa común multi-arquitectura (ARM64 / RISC-V) | Fase 3 | Se consolida contrastando x64 real contra una segunda CPU real, con descriptor de target e intrínsecos explícitos |
