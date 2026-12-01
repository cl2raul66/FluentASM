<#
.SYNOPSIS
    Verifica los glifos de iconos del IDE contra el manifiesto oficial de
    Fluent System Icons y contra la tabla cmap de la fuente incluida.

.DESCRIPTION
    Comprueba cuatro cosas:

      1. Que cada constante de Models/FluentIcon.cs tenga un nombre oficial
         que exista en el manifiesto de referencia, que el glifo declarado
         coincida con el codepoint del manifiesto y que ese codepoint exista
         en la tabla cmap de FluentSystemIcons-Regular.ttf.

      2. Que cada glifo literal del XAML (Glyph="&#xXXXX;") tenga delante un
         comentario con su nombre oficial y que ambos coincidan con el
         manifiesto y con la cmap.

      3. Que no exista ningún escape \uXXXX fuera del catálogo: el catálogo es
         la única fuente de verdad de los glifos.

      4. Con -RefreshOfficial, que el manifiesto de referencia siga
         coincidiendo con el JSON oficial del commit fijado.

    El manifiesto de referencia (FluentSystemIcons-Regular.used.json) es una
    copia reducida del JSON oficial del commit
    a3de63245b4fa49c30e20d9838593a105affe774 de microsoft/fluentui-system-icons
    con los iconos que usa el IDE. No se distribuye el JSON completo.

.PARAMETER RefreshOfficial
    Descarga el JSON oficial del commit fijado y regenera el manifiesto de
    referencia antes de verificar.

.EXAMPLE
    pwsh -File src/FluentASM_IDE/Assets/Fonts/verify-fluent-icons.ps1
#>
[CmdletBinding()]
param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path,
    [switch]$RefreshOfficial
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$ttfPath = Join-Path $PSScriptRoot 'FluentSystemIcons-Regular.ttf'
$manifestPath = Join-Path $PSScriptRoot 'FluentSystemIcons-Regular.used.json'
$catalogPath = Join-Path $ProjectRoot 'src\FluentASM_IDE\Models\FluentIcon.cs'

$officialRepository = 'microsoft/fluentui-system-icons'
$officialCommit = 'a3de63245b4fa49c30e20d9838593a105affe774'
$officialJsonPath = "fonts/FluentSystemIcons-Regular.json"

if (-not (Test-Path $ttfPath)) { throw "No se encuentra la fuente: $ttfPath" }
if (-not (Test-Path $manifestPath)) { throw "No se encuentra el manifiesto: $manifestPath" }
if (-not (Test-Path $catalogPath)) { throw "No se encuentra el catálogo: $catalogPath" }

# ---------------------------------------------------------------------------
# Manifiesto oficial: nombre -> codepoint.
# ---------------------------------------------------------------------------
function Get-OfficialManifest {
    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json

    if ($manifest.source.repository -ne $officialRepository) {
        throw "El manifiesto no apunta al repositorio oficial $($officialRepository)."
    }

    if ($manifest.source.commit -ne $officialCommit) {
        throw "El manifiesto no apunta al commit oficial $officialCommit."
    }

    $map = @{}
    foreach ($property in $manifest.icons.PSObject.Properties) {
        $map[$property.Name] = [Convert]::ToInt32($property.Value.Substring(2), 16)
    }

    return $map
}

function Update-OfficialManifest {
    param([Parameter(Mandatory)] [hashtable] $Current)

    $ProgressPreference = 'SilentlyContinue'
    $uri = "https://raw.githubusercontent.com/$officialRepository/$officialCommit/$officialJsonPath"
    Write-Host "Descargando el manifiesto oficial: $uri"

    $official = (Invoke-WebRequest -Uri $uri -UseBasicParsing).Content | ConvertFrom-Json

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add('{')
    $lines.Add('  "source": {')
    $lines.Add("    `"repository`": `"$officialRepository`",")
    $lines.Add("    `"commit`": `"$officialCommit`",")
    $lines.Add("    `"file`": `"$officialJsonPath`",")
    $lines.Add("    `"font`": `"fonts/FluentSystemIcons-Regular.ttf`",")
    $lines.Add('    "license": "MIT"')
    $lines.Add('  },')
    $lines.Add('  "icons": {')

    $names = @($Current.Keys | Sort-Object)
    for ($index = 0; $index -lt $names.Count; $index++) {
        $name = $names[$index]
        if ($null -eq $official.$name) {
            throw "El icono oficial '$name' ya no existe en el commit $officialCommit."
        }

        $codePoint = [int]$official.$name
        $comma = if ($index -lt $names.Count - 1) { ',' } else { '' }
        $lines.Add(('    "{0}": "U+{1}"{2}' -f $name, $codePoint.ToString('X4'), $comma))
    }

    $lines.Add('  }')
    $lines.Add('}')

    Set-Content -Path $manifestPath -Value ($lines -join "`n") -Encoding utf8
    Write-Host 'Manifiesto de referencia regenerado.' -ForegroundColor Green
}

# ---------------------------------------------------------------------------
# Lectura de la tabla cmap de la fuente TrueType.
# ---------------------------------------------------------------------------
function Read-CmapCodePoints {
    param([Parameter(Mandatory)] [string] $Path)

    $bytes = [System.IO.File]::ReadAllBytes($Path)

    function Read-U16([int] $Offset) {
        return ([int]$bytes[$Offset] * 256) + [int]$bytes[$Offset + 1]
    }

    function Read-U32([int] $Offset) {
        return ([int]$bytes[$Offset] * 16777216) +
               ([int]$bytes[$Offset + 1] * 65536) +
               ([int]$bytes[$Offset + 2] * 256) +
               [int]$bytes[$Offset + 3]
    }

    $numTables = Read-U16 4
    $cmapOffset = -1
    for ($i = 0; $i -lt $numTables; $i++) {
        $record = 12 + ($i * 16)
        $tag = [System.Text.Encoding]::ASCII.GetString($bytes, $record, 4)
        if ($tag -eq 'cmap') {
            $cmapOffset = Read-U32 ($record + 8)
            break
        }
    }

    if ($cmapOffset -lt 0) { throw 'La fuente no contiene tabla cmap.' }

    $numSubtables = Read-U16 ($cmapOffset + 2)
    $codePoints = [System.Collections.Generic.HashSet[int]]::new()

    for ($i = 0; $i -lt $numSubtables; $i++) {
        $record = $cmapOffset + 4 + ($i * 8)
        $platformId = Read-U16 $record
        $subtableOffset = $cmapOffset + (Read-U32 ($record + 4))
        $format = Read-U16 $subtableOffset

        if ($format -eq 4 -and $platformId -eq 3) {
            $segCount = Read-U16 ($subtableOffset + 6) / 2
            $endCodes = $subtableOffset + 14
            $startCodes = $endCodes + ($segCount * 2) + 2
            for ($seg = 0; $seg -lt $segCount; $seg++) {
                $start = Read-U16 ($startCodes + ($seg * 2))
                $end = Read-U16 ($endCodes + ($seg * 2))
                if ($start -eq 0xFFFF) { continue }
                for ($cp = $start; $cp -le $end; $cp++) {
                    [void]$codePoints.Add($cp)
                }
            }
        }
        elseif ($format -eq 12 -and $platformId -eq 3) {
            $numGroups = Read-U32 ($subtableOffset + 12)
            for ($group = 0; $group -lt $numGroups; $group++) {
                $groupOffset = $subtableOffset + 16 + ($group * 12)
                $start = Read-U32 $groupOffset
                $end = Read-U32 ($groupOffset + 4)
                for ($cp = $start; $cp -le $end; $cp++) {
                    [void]$codePoints.Add($cp)
                }
            }
        }
    }

    return $codePoints
}

$byName = Get-OfficialManifest
if ($RefreshOfficial) {
    Update-OfficialManifest -Current $byName
    $byName = Get-OfficialManifest
}

$cmap = Read-CmapCodePoints -Path $ttfPath

$errors = [System.Collections.Generic.List[string]]::new()
$checked = [System.Collections.Generic.List[string]]::new()

function Test-Icon {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [int] $CodePoint,
        [Parameter(Mandatory)] [string] $Origin
    )

    if (-not $byName.ContainsKey($Name)) {
        $errors.Add("${Origin}: '$Name' no existe en el manifiesto de referencia.")
        return
    }

    $expected = $byName[$Name]
    if ($expected -ne $CodePoint) {
        $message = "${Origin}: U+{0:X4} no coincide con el manifiesto ({1} -> U+{2:X4})." -f $CodePoint, $Name, $expected
        $errors.Add($message)
        return
    }

    if (-not $cmap.Contains($CodePoint)) {
        $message = "${Origin}: U+{0:X4} ({1}) no existe en la cmap de la fuente." -f $CodePoint, $Name
        $errors.Add($message)
        return
    }

    $checked.Add(("{0,-34} U+{1:X4}  {2}" -f $Origin, $CodePoint, $Name))
}

# ---------------------------------------------------------------------------
# 1) Catalogo C#: nombre oficial y glifo deben coincidir.
# ---------------------------------------------------------------------------
$catalogText = Get-Content $catalogPath -Raw
$catalogPattern = 'public const string\s+(?<field>\w+)\s*=\s*"\\u(?<code>[0-9A-Fa-f]{4})";\s*//\s*(?<name>ic_fluent_\w+)'
$catalogMatches = [regex]::Matches($catalogText, $catalogPattern)
if ($catalogMatches.Count -eq 0) {
    throw 'No se encontró ningún icono en el catálogo FluentIcon.cs.'
}

foreach ($match in $catalogMatches) {
    Test-Icon -Name $match.Groups['name'].Value `
              -CodePoint ([Convert]::ToInt32($match.Groups['code'].Value, 16)) `
              -Origin ("FluentIcon." + $match.Groups['field'].Value)
}

# Toda entrada del manifiesto debe estar usada por el catálogo: el manifiesto
# no puede conservar iconos que el IDE ya no usa.
$usedNames = @($catalogMatches | ForEach-Object { $_.Groups['name'].Value })
foreach ($name in $byName.Keys) {
    if ($usedNames -notcontains $name) {
        $errors.Add("Manifiesto: '$name' ya no lo usa ningún icono del catálogo.")
    }
}

# ---------------------------------------------------------------------------
# 2) Glifos literales del XAML: el comentario anterior declara el nombre.
# ---------------------------------------------------------------------------
$xamlFiles = Get-ChildItem -Path (Join-Path $ProjectRoot 'src\FluentASM_IDE') -Recurse -Filter '*.xaml' |
    Where-Object { $_.FullName -notmatch '[\\/]obj[\\/]|[\\/]bin[\\/]' }

foreach ($file in $xamlFiles) {
    $text = Get-Content $file.FullName -Raw

    $names = @([regex]::Matches($text, '<!--\s*(?<name>ic_fluent_\w+)\s*-->') |
        ForEach-Object { $_.Groups['name'].Value })
    $glyphs = @([regex]::Matches($text, 'Glyph="&#x(?<code>[0-9A-Fa-f]{4,6});"') |
        ForEach-Object { [Convert]::ToInt32($_.Groups['code'].Value, 16) })

    if ($names.Count -ne $glyphs.Count) {
        $message = "{0}: {1} comentario(s) de icono oficial para {2} glifo(s)." -f $file.Name, $names.Count, $glyphs.Count
        $errors.Add($message)
        continue
    }

    for ($i = 0; $i -lt $names.Count; $i++) {
        Test-Icon -Name $names[$i] -CodePoint $glyphs[$i] -Origin $file.Name
    }
}

# ---------------------------------------------------------------------------
# 3) Ningun escape \uXXXX fuera del catalogo.
# ---------------------------------------------------------------------------
$csharpFiles = Get-ChildItem -Path (Join-Path $ProjectRoot 'src\FluentASM_IDE') -Recurse -Filter '*.cs' |
    Where-Object { $_.FullName -notmatch '[\\/]obj[\\/]|[\\/]bin[\\/]' -and $_.FullName -ne $catalogPath }

foreach ($file in $csharpFiles) {
    $text = Get-Content $file.FullName -Raw
    foreach ($match in [regex]::Matches($text, '"\\u(?<code>[0-9A-Fa-f]{4})"')) {
        $message = "{0}: escape U+{1:X4} fuera del catálogo FluentIcon." -f $file.Name, [Convert]::ToInt32($match.Groups['code'].Value, 16)
        $errors.Add($message)
    }
}

# ---------------------------------------------------------------------------
# Resultado.
# ---------------------------------------------------------------------------
$unique = $checked | Sort-Object -Unique
$unique | ForEach-Object { Write-Host "  OK  $_" }
Write-Host ''
Write-Host ("Glifos verificados: {0}" -f $unique.Count)

if ($errors.Count -gt 0) {
    Write-Host ''
    foreach ($errorMessage in $errors) { Write-Host "  ERROR  $errorMessage" -ForegroundColor Red }
    Write-Host ''
    throw ("Fallo la verificacion de {0} glifo(s)." -f $errors.Count)
}

Write-Host 'Verificacion de iconos Fluent System Icons: correcta.' -ForegroundColor Green
