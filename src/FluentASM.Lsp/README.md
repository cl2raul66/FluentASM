# FluentASM.Lsp

Servicio de lenguaje de FluentASM: diagnósticos, resaltado, autocompletado contextual, hover, símbolos, acciones rápidas y formato. Es una biblioteca `net10.0` sin dependencias de WinUI ni de `Windows.Storage`, por lo que puede ejecutarse en cualquier host .NET.

> [!WARNING]
> FluentASM está en desarrollo activo y **no es estable**. Los contratos de `FluentASM.Lsp` pueden cambiar sin compatibilidad.

## Papel en la arquitectura

La dirección es `FluentASM.Core` → `FluentASM.Lsp` → `FluentASM_IDE`:

- **`FluentASM.Core`** conserva la verdad del lenguaje: léxico, parser, semántica, catálogo y diagnósticos.
- **`FluentASM.Lsp`** proyecta esa verdad como servicio de lenguaje reutilizable. No duplica catálogos ni reglas.
- **`FluentASM_IDE`** consume el servicio y solo aporta presentación y política de edición.

Todos los servicios parten del mismo `DocumentStore`: el pipeline de análisis se ejecuta una vez por versión del documento y el snapshot resultante alimenta diagnósticos, resaltado, completado, hover y símbolos.

## Contratos

### `ILanguageService` (`ILanguageService.cs`)

| Operación | Uso |
|---|---|
| `OpenDocument` / `UpdateDocument` / `CloseDocument` | Ciclo de vida de documentos versionados |
| `SetDocumentGroup` / `ClearDocumentGroup` | Fuentes que comparten análisis semántico (composición de proyecto) |
| `GetDocumentText` / `GetSnapshot` | Texto vigente y snapshot de análisis reutilizable |
| `ValidateDocument` | Diagnósticos LSP del documento |
| `GetCompletions` | Sugerencias contextuales en una posición |
| `GetHover` | Documentación emergente del elemento en una posición |
| `GetDocumentSymbols` | Árbol de símbolos del documento |
| `GetCodeActions` | Acciones rápidas y correcciones del lenguaje |
| `GetHighlightTokens` | Tokens y comentarios clasificados para el resaltado |

### `IFormattingService` (`IFormattingService.cs`)

| Operación | Uso |
|---|---|
| `FormatDocument` | Formatea el documento completo |
| `FormatRange` | Formatea las líneas tocadas por un rango |
| `FormatOnType` | Formateo acotado al escribir `}` o `->` |
| `GetIndentUnit` | Unidad de indentación efectiva (`.editorconfig` o valor del repositorio) |

### `FluentLanguageServer` (`Server/FluentLanguageServer.cs`)

Implementación de ambos contratos. Se construye con un `ILoggerFactory?` opcional y un `IncidentRecorder?` opcional para el registro estructurado de fallos. `DocumentFilePath` permite resolver `.editorconfig` desde el directorio del documento.

Ejemplo mínimo de consumo:

```csharp
using FluentASM.Lsp;
using FluentASM.Lsp.Protocol;
using FluentASM.Lsp.Server;

ILanguageService language = new FluentLanguageServer();
const string uri = "file:///C:/proyecto/sourcesCode.fasm";
language.OpenDocument(uri, texto, version: 1);

IReadOnlyList<LspDiagnostic> diagnostics = language.ValidateDocument(uri);
CompletionList completions = language.GetCompletions(uri, new Position(3, 8));
```

## Estructura

```text
FluentASM.Lsp/
  ILanguageService.cs       → contrato del servicio de lenguaje
  IFormattingService.cs     → contrato del motor de formato
  Catalog/                  → LspCatalog: metadatos y documentación de directivas y miembros
  Completion/               → ContextualCompletionProvider: candidatos por contexto
  Diagnostics/              → IncidentRecorder: registro estructurado de fallos internos
  Formatting/               → FasmFormatter, EditorConfigResolver, opciones y constructor de ediciones
  Protocol/                 → tipos LSP: Completion, Diagnostic, Hover, Position, Symbol, TextEdit, CodeAction, HighlightToken
  Server/                   → FluentLanguageServer, DocumentStore, DocumentSnapshot, TokenClassifier, DiagnosticTranslator
```

## Transporte

Hoy el servicio se consume *in-process* desde `FluentASM_IDE`. La Fase 3A de `plan-0005-fase3-multiarquitectura.md` añade un host estándar JSON-RPC 2.0 por stdio que reutiliza el mismo `DocumentStore`, los mismos proveedores y el mismo motor de formato, manteniendo el cliente interno.

## Compilar y consumir

```powershell
dotnet build src/FluentASM.slnx -c Release
```

El proyecto se referencia desde la solución (`FluentASM.Lsp.csproj`); su única referencia de proyecto es `FluentASM.Core` y su dependencia NuGet es `Microsoft.Extensions.Logging`. Se publica como `FluentASM.Lsp-v<versión>.zip` dentro del flujo de releases.

## Validación

No existen proyectos de pruebas formales (`*Tests.csproj`). La validación se hace con:

1. `dotnet build src/FluentASM.slnx -c Release` con 0 errores y 0 advertencias.
2. Uso desde el IDE sobre `src/fSample` y `src/myCalculator`: diagnósticos, completado, hover, símbolos, acciones rápidas y formato.
3. `dotnet run --project src/FluentASM.Sample/FluentASM.Sample.csproj -c Release` para la validación del compilador, que consume la misma verdad de `Core`.

## Documentación relacionada

- [README raíz](../../README.md)
- [CONTRIBUTING.md](../../CONTRIBUTING.md)
- [FluentASM_IDE](../FluentASM_IDE/README.md)
- [FLUENT_SYNTAX.md](../../FLUENT_SYNTAX.md)
- [FLUENT_SYNTAX_X64.md](../../FLUENT_SYNTAX_X64.md)
- [plan-0005-fase3-multiarquitectura.md](../../plan-0005-fase3-multiarquitectura.md)

## Licencia

MIT. Ver [LICENSE](../../LICENSE).
