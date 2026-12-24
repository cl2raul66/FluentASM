# fSample — ejemplo integral para QEMU

Proyecto único de validación manual del IDE. Ejercita el flujo completo de
Fase 2B: formateo, guardado, compilación real, empaquetado `.img` y lanzamiento
de QEMU con `F5` o `/run`.

## Alcance

- Es **un solo proyecto**, no un `.fworkspace`: el modo multi-proyecto
  pertenece a Fase 2C y todavía no está disponible.
- No se añade a `FluentASM.slnx` ni sustituye a `src/miCalculadoraCli`, que se
  conserva como ejemplo mínimo de compilación y llamada entre rutinas.
- No modifica `src/FluentASM.Sample/samples/`, que sigue siendo el banco
  estable de validación automática del compilador.
- `fSample.x64` y `fSample.img` son artefactos generados e ignorados por Git.

## Resultado esperado

La consola de QEMU muestra por COM1:

```text
hola, mundo
```

Después la CPU queda detenida con `cpu.halt()`; la consola permanece abierta
porque el IDE lanza QEMU con `cmd.exe /k`.

## Qué demuestra

- Datos iniciales en `.data`: `mensaje` ocupa `byte:16` con la cadena
  `"hola, mundo"` rellenada con NUL.
- Una rutina (`imprimirBloque`) con entrada declarada y contrato
  `ipr.flowCall(c -> c.target(...).inputs(...))`, invocada dos veces desde
  `main` con cada mitad de 8 bytes del mensaje (`mensaje:0..7.value` y
  `mensaje:8..15.value`).
- Bucle que recorre el bloque con `gpr0.shiftRightLogical(bit:8)` y emite cada
  byte por COM1 con `port.outputIO(address gpr2:16 value gpr0:8)`.
- **Prueba lógica explícita sobre `frf`** (Decisión 0042): 
  `(frf.zero; frf.parity; frf.carry(0); frf.overflow(0)).test(gpr0:8)` evalúa
  el byte corriente sin escribir ningún GPR y `ipr.flowJump(@fin if frf.zero)`
  corta el bloque al encontrar el NUL de relleno; el mismo estado de `frf.zero`
  gobierna el retorno al inicio con `if not frf.zero`.
- Carga explícita de la dirección del puerto con `gpr2.copy(port.com1)`,
  una sola vez por bloque.
- Cierre limpio con `cpu.halt()`.

## Desde la CLI

```text
fluentasm build src/fSample/fSample.fproj
fluentasm boot-image src/fSample/fSample.fproj --qemu
```

El IDE genera la `.img` derivada de `fSample.x64` y la ejecuta con
`-cpu max -serial mon:stdio -display none -no-reboot`.
