# myCalculator — banco manual de Fase 2C

Workspace de validación para publicación multi-proyecto por composición de
fuentes. No forma parte de `FluentASM.slnx`.

## Estructura

```text
src/myCalculator/
├── myCalculator.fworkspace
├── myCalculator.x64            salida pública, generada al compilar
├── myCalculator.img            imagen de arranque, generada al ejecutar
├── README.md
└── src/
    ├── core/                    application, entryPoint = main
    ├── additionOperation/       part, define sumar
    └── subtractionOperation/    part, define restar
```

- `core` es la única `application`: declara `entryPoint = main` y el nombre
  `output = myCalculator.x64`. La publicación del workspace escribe ese archivo
  en la raíz, junto al `.fworkspace`, no dentro de `src/core/`.
- `additionOperation` y `subtractionOperation` son `part`: no declaran
  `entryPoint` ni `output` y no generan artefactos propios.
- El IDE abre el workspace sin pestañas; `Ctrl+Tab` y `Ctrl+Shift+Tab`
  recorren `core`, `additionOperation` y `subtractionOperation`.
- El selector split del `StatusDock` avanza al siguiente proyecto con el botón
  principal y abre la lista de proyectos y fuentes con la flecha. Permanece
  oculto mientras no hay ningún documento abierto.

## Publicación y auditoría desde CLI

```text
fluentasm build src/myCalculator/myCalculator.fworkspace
fluentasm build src/myCalculator/myCalculator.fworkspace --map
```

- Ambos comandos publican la aplicación `core` con sus partes mediante el mismo
  `WorkspacePublisher` que usa el IDE y escriben una única
  `src/myCalculator/myCalculator.x64` en la raíz del workspace.
- `--map` añade el informe de `ImageMap.Format()` de esa misma imagen:
  entrada, secciones, símbolos, offsets, tamaños, instrucciones y bytes finales.
- El mapa permite comprobar que `main`, `sumar` y `restar` forman parte de la
  imagen publicada y relacionar un offset observado con una rutina, pero no es
  un depurador ni correlaciona instrucciones con líneas `.fasm`.
- Las partes no generan `.x64`, `.img` ni `.bin` propios, y `--map` no cambia
  los bytes ni la ruta de salida.
- La imagen no lleva relleno de alineación: `main` está en el offset `0` y
  `.data` empieza justo después de `.execute`. La suma de las secciones del
  mapa coincide exactamente con el tamaño de `myCalculator.x64`.

## Validación manual

1. Abrir `src/myCalculator/myCalculator.fworkspace` desde el IDE.
2. Comprobar que el botón principal del selector avanza de proyecto y que la
   flecha lista `core (application)`, `additionOperation (part)` y
   `subtractionOperation (part)` sin cerrarse ni robar el foco al editor.
3. Comprobar que `Ctrl+/` abre la paleta de comandos con el foco en el editor
   y después de usar el selector del dock.
4. Editar en cualquiera de los tres proyectos y pulsar `Ctrl+B`.
5. Verificar que solo se escribe `src/myCalculator/myCalculator.x64` y que no
   aparecen `.x64`, `.img` ni `.bin` dentro de `src/` ni en las partes.
6. Pulsar `F5` y comprobar en QEMU/COM1 la salida `82` seguida de salto de
   línea: `5 + 3` y `5 - 3`.
7. Comprobar que los diagnósticos de una fuente solo aparecen en su documento
   y que cruzar de proyecto no borra el estado de compilación de la
   publicación.

`myCalculator.x64` y `myCalculator.img` están ignorados por `.gitignore`.
