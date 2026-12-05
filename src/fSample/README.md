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
FluentASM bare metal en QEMU
10 + 20 = 30
```

Después la CPU queda detenida con `Cpu.halt()`; la consola permanece abierta
porque el IDE lanza QEMU con `cmd.exe /k`.

## Qué demuestra

- Datos iniciales en `.data`, incluida una cadena ASCII terminada en NUL.
- Una rutina (`imprimirCadena`) con entrada declarada y contrato `Ipr.flowCall`.
- Bucle con puntero, direccionamiento indirecto `Byte:1 [Gpr3]` y salto
  condicional sobre `Frf.zero`.
- Llamada a `sumar` con entradas y salida verificadas por el compilador.
- Aritmética, división y conservación del resto con `Stack.push` / `pop`.
- Salida de caracteres por el puerto serie COM1 (`0x03F8`).
- Cierre limpio con `Cpu.halt()`.

## Desde la CLI

```text
fluentasm build src/fSample/fSample.fproj
fluentasm boot-image src/fSample/fSample.fproj --qemu
```

El IDE genera la `.img` derivada de `fSample.x64` y la ejecuta con
`-serial mon:stdio -display none -no-reboot`.
