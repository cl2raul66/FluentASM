<#
.SYNOPSIS
    Verifica los iconos vectoriales del IDE contra el manifiesto oficial de
    Fluent UI System Icons.

.DESCRIPTION
    Comprueba cinco cosas:

      1. Que Models/FluentIcon.cs declare un trazo por cada icono oficial
         usado, que Models/FluentIconKind.cs los referencie todos y que no
         queden iconos huérfanos en ninguna de las dos direcciones.

      2. Que el manifiesto de referencia (FluentSystemIcons-Regular.used.json)
         contenga exactamente los mismos iconos, con el mismo trazo, y que
         apunte al repositorio, al commit y a la licencia oficiales.

      3. Que el trazo solo use la gramática que entiende el interpretador de
         Services/FluentIconGeometry.cs: «M», «L», «H», «V», «C» y «Z» en
         coordenadas absolutas.

      4. Que el XAML no contenga glifos literales ni fuentes de iconos: los
         iconos se dibujan con el control Controls/FluentIconView.

      5. Que no exista ningún escape \uXXXX fuera del catálogo.

    Con -RefreshOfficial, además, descarga el SVG de cada icono del commit
    fijado y el manifiesto oficial de la fuente, y contrasta el trazo y el
    punto de código con el catálogo.

    El manifiesto de referencia es una copia reducida con los iconos que usa
    el IDE. No se distribuye el JSON completo ni los SVG.

.PARAMETER RefreshOfficial
    Descarga los SVG oficiales del commit fijado y los contrasta con el
    catálogo y con el manifiesto de referencia.

.EXAMPLE
    pwsh -File src/FluentASM_IDE/Assets/Icons/verify-fluent-icons.ps1
#>
[CmdletBinding()]
param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path,
    [switch]$RefreshOfficial
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$manifestPath = Join-Path $PSScriptRoot 'FluentSystemIcons-Regular.used.json'
$catalogPath = Join-Path $ProjectRoot 'src\FluentASM_IDE\Models\FluentIcon.cs'
$kindPath = Join-Path $ProjectRoot 'src\FluentASM_IDE\Models\FluentIconKind.cs'
$idePath = Join-Path $ProjectRoot 'src\FluentASM_IDE'

$officialRepository = 'microsoft/fluentui-system-icons'
$officialCommit = 'a3de63245b4fa49c30e20d9838593a105affe774'
$officialJsonPath = 'fonts/FluentSystemIcons-Regular.json'

# Gramática que el interpretador de Services/FluentIconGeometry.cs admite.
$supportedCommands = 'M', 'L', 'H', 'V', 'C', 'Z'

if (-not (Test-Path $manifestPath)) { throw "No se encuentra el manifiesto: $manifestPath" }
if (-not (Test-Path $catalogPath)) { throw "No se encuentra el catálogo: $catalogPath" }
if (-not (Test-Path $kindPath)) { throw "No se encuentra el catálogo de iconos: $kindPath" }

$errors = [System.Collections.Generic.List[string]]::new()
$checked = [System.Collections.Generic.List[string]]::new()

# ---------------------------------------------------------------------------
# 1) Catálogo de trazos: cada constante declara su nombre oficial.
# ---------------------------------------------------------------------------
$catalogText = Get-Content $catalogPath -Raw
$catalogPattern = '<remarks>(?<name>ic_fluent_\w+)</remarks>\s*private const string (?<field>\w+) = "(?<path>[^"]+)";'
$catalogMatches = [regex]::Matches($catalogText, $catalogPattern)
if ($catalogMatches.Count -eq 0) {
    throw 'No se encontró ningún icono en el catálogo FluentIcon.cs.'
}

$catalog = @{}
foreach ($match in $catalogMatches) {
    $name = $match.Groups['name'].Value
    if ($catalog.ContainsKey($name)) {
        $errors.Add("Catálogo: el icono oficial '$name' está declarado más de una vez.")
        continue
    }

    $catalog[$name] = [pscustomobject]@{
        Field = $match.Groups['field'].Value
        Path = $match.Groups['path'].Value
    }
}

# ---------------------------------------------------------------------------
# 2) El enum de iconos referencia todos los trazos y solo esos.
# ---------------------------------------------------------------------------
$kindText = Get-Content $kindPath -Raw
$kindMatches = [regex]::Matches($kindText, '(?m)^[ \t]*(?<kind>\w+),[ \t]*$')
if ($kindMatches.Count -eq 0) {
    throw 'No se encontró ningún icono en el catálogo FluentIconKind.cs.'
}

$kinds = @($kindMatches | ForEach-Object { $_.Groups['kind'].Value })
if ($kinds -notcontains 'None') {
    $errors.Add('FluentIconKind: falta el valor «None».')
}

$switchMatches = [regex]::Matches($catalogText, 'FluentIconKind\.(?<kind>\w+) => (?<field>\w+),')
if ($switchMatches.Count -eq 0) {
    throw 'No se encontró ninguna asignación de icono en FluentIcon.cs.'
}

$fieldByName = @{}
foreach ($match in $switchMatches) {
    $kind = $match.Groups['kind'].Value
    $field = $match.Groups['field'].Value

    if ($kinds -notcontains $kind) {
        $errors.Add("FluentIcon: el icono «$kind» no existe en FluentIconKind.cs.")
        continue
    }

    if ($fieldByName.ContainsKey($kind)) {
        $errors.Add("FluentIcon: el icono «$kind» tiene más de un trazo.")
        continue
    }

    $fieldByName[$kind] = $field
}

foreach ($kind in $kinds) {
    if ($kind -eq 'None') { continue }
    if (-not $fieldByName.ContainsKey($kind)) {
        $errors.Add("FluentIconKind: el icono «$kind» no tiene trazo en FluentIcon.cs.")
    }
}

$usedFields = @($fieldByName.Values)
foreach ($match in $catalogMatches) {
    $field = $match.Groups['field'].Value
    if ($usedFields -notcontains $field) {
        $errors.Add("FluentIcon: el trazo '$field' no lo usa ningún icono de FluentIconKind.cs.")
    }
}

# Icono del enum que usa cada trazo del catálogo.
$kindByField = @{}
foreach ($kind in $fieldByName.Keys) {
    $kindByField[$fieldByName[$kind]] = $kind
}

# ---------------------------------------------------------------------------
# 3) Gramática del trazo: solo comandos absolutos conocidos.
# ---------------------------------------------------------------------------
foreach ($name in $catalog.Keys) {
    $path = $catalog[$name].Path
    # Solo letras que no sean la 'e' de notacion cientifica dentro de un numero (p. ej. 7.02246e-06).
    $commands = @([regex]::Matches($path, '(?<![0-9.])[A-Za-z]') | ForEach-Object { $_.Value })
    foreach ($command in $commands) {
        if ($supportedCommands -notcontains $command) {
            $errors.Add("Catálogo: '$name' usa el comando «$command», que el interpretador no admite.")
        }
    }
}

# ---------------------------------------------------------------------------
# 4) Manifiesto de referencia: mismos iconos y mismos trazos.
# ---------------------------------------------------------------------------
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json

if ($manifest.source.repository -ne $officialRepository) {
    $errors.Add("Manifiesto: no apunta al repositorio oficial $officialRepository.")
}

if ($manifest.source.commit -ne $officialCommit) {
    $errors.Add("Manifiesto: no apunta al commit oficial $officialCommit.")
}

if ($manifest.source.license -ne 'MIT') {
    $errors.Add('Manifiesto: la licencia declarada no es MIT.')
}

$manifestNames = @($manifest.icons.PSObject.Properties.Name)
foreach ($name in $catalog.Keys) {
    if ($manifestNames -notcontains $name) {
        $errors.Add("Manifiesto: falta el icono oficial '$name'.")
        continue
    }

    $entry = $manifest.icons.$name
    if ($entry.path -ne $catalog[$name].Path) {
        $errors.Add("Manifiesto: el trazo de '$name' no coincide con el catálogo.")
    }

    $checked.Add(("{0,-42} {1,-24} {2}" -f $name, $kindByField[$catalog[$name].Field], $catalog[$name].Field))
}

foreach ($name in $manifestNames) {
    if (-not $catalog.ContainsKey($name)) {
        $errors.Add("Manifiesto: el icono '$name' ya no lo usa el catálogo.")
    }
}

# ---------------------------------------------------------------------------
# 5) Ni glifos literales en el XAML ni escapes fuera del catálogo.
# ---------------------------------------------------------------------------
$xamlFiles = Get-ChildItem -Path $idePath -Recurse -Filter '*.xaml' |
    Where-Object { $_.FullName -notmatch '[\\/]obj[\\/]|[\\/]bin[\\/]' }

foreach ($file in $xamlFiles) {
    $text = Get-Content $file.FullName -Raw

    foreach ($match in [regex]::Matches($text, '<FontIcon\b')) {
        $errors.Add("{0}: usa un «FontIcon»; los iconos se dibujan con FluentIconView." -f $file.Name)
        break
    }

    foreach ($match in [regex]::Matches($text, '\bGlyph\s*=\s*"')) {
        $errors.Add("{0}: declara un glifo literal; el icono se indica con «FluentIconKind»." -f $file.Name)
        break
    }

    if ($text -match 'FluentIconFontFamily') {
        $errors.Add("{0}: usa la familia de la fuente de iconos; los iconos son vectoriales." -f $file.Name)
    }
}

$csharpFiles = Get-ChildItem -Path $idePath -Recurse -Filter '*.cs' |
    Where-Object { $_.FullName -notmatch '[\\/]obj[\\/]|[\\/]bin[\\/]' -and $_.FullName -ne $catalogPath }

foreach ($file in $csharpFiles) {
    $text = Get-Content $file.FullName -Raw
    foreach ($match in [regex]::Matches($text, '"\\u(?<code>[0-9A-Fa-f]{4})"')) {
        $errors.Add("{0}: escape U+{1:X4} fuera del catálogo FluentIcon." -f $file.Name, [Convert]::ToInt32($match.Groups['code'].Value, 16))
    }
}

# ---------------------------------------------------------------------------
# 6) Contraste con los SVG oficiales del commit fijado.
# ---------------------------------------------------------------------------
if ($RefreshOfficial) {
    $ProgressPreference = 'SilentlyContinue'

    foreach ($name in $catalog.Keys) {
        if ($manifestNames -notcontains $name) {
            continue
        }

        $entry = $manifest.icons.$name
        $svgPath = ($entry.svg -replace ' ', '%20')
        $uri = "https://raw.githubusercontent.com/$officialRepository/$officialCommit/$svgPath"

        $svg = (Invoke-WebRequest -Uri $uri -UseBasicParsing).Content
        $match = [regex]::Match($svg, '<path[^>]*\sd="(?<path>[^"]+)"')
        if (-not $match.Success) {
            $errors.Add("SVG oficial: '$name' no tiene un atributo «d» legible.")
            continue
        }

        if ($match.Groups['path'].Value -ne $catalog[$name].Path) {
            $errors.Add("SVG oficial: el trazo de '$name' no coincide con el catálogo.")
        }
    }

    $uri = "https://raw.githubusercontent.com/$officialRepository/$officialCommit/$officialJsonPath"
    $official = (Invoke-WebRequest -Uri $uri -UseBasicParsing).Content | ConvertFrom-Json
    $officialNames = @($official.PSObject.Properties.Name)

    foreach ($name in $catalog.Keys) {
        if ($officialNames -notcontains $name) {
            $errors.Add("Manifiesto oficial: el icono '$name' ya no existe en el commit $officialCommit.")
            continue
        }

        if ($manifestNames -notcontains $name) {
            continue
        }

        $entry = $manifest.icons.$name
        $expected = 'U+{0:X4}' -f [int]$official.$name
        if ($entry.codepoint -ne $expected) {
            $errors.Add("Manifiesto: el punto de código de '$name' no coincide con el oficial ($expected).")
        }
    }
}

# ---------------------------------------------------------------------------
# Resultado.
# ---------------------------------------------------------------------------
$unique = $checked | Sort-Object -Unique
$unique | ForEach-Object { Write-Host "  OK  $_" }
Write-Host ''
Write-Host ("Iconos verificados: {0}" -f $unique.Count)

if ($errors.Count -gt 0) {
    Write-Host ''
    foreach ($errorMessage in $errors) { Write-Host "  ERROR  $errorMessage" -ForegroundColor Red }
    Write-Host ''
    throw ("Fallo la verificacion de {0} icono(s)." -f $errors.Count)
}

Write-Host 'Verificacion de iconos Fluent System Icons: correcta.' -ForegroundColor Green
