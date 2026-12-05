<#
.SYNOPSIS
    Genera el icono multirresolución de la aplicación (Assets\AppIcon.ico) a
    partir del logotipo de rsc\logo.png.

.DESCRIPTION
    El .exe lleva el icono como recurso de Win32 (propiedad ApplicationIcon
    del .csproj) y la ventana lo aplica además con AppWindow.SetIcon, así que
    este archivo es el icono que ve el usuario en la barra de tareas y en el
    título de las ventanas cuando la aplicación va desempaquetada. En MSIX el
    icono de la barra de tareas sale de los PNG de la familia Square44x44Logo.

    El formato es el habitual: una entrada PNG para 256 px (la que eligen las
    superficies modernas) y entradas DIB de 32 bits con canal alfa para 128,
    64, 48, 32 y 16 px (las que necesitan las API heredadas).

.EXAMPLE
    pwsh -File rsc\generate-app-icon.ps1

.EXAMPLE
    pwsh -File rsc\generate-app-icon.ps1 -Source rsc\logo.png -Sizes 16,32,48
#>
[CmdletBinding()]
param(
    # Logotipo de origen, con canal alfa.
    [string]$Source = (Join-Path $PSScriptRoot 'logo.png'),

    # Icono que se genera.
    [string]$Output = (Join-Path $PSScriptRoot '..\src\FluentASM_IDE\Assets\AppIcon.ico'),

    # Tamaños, en píxeles, de cada entrada del icono.
    [int[]]$Sizes = @(256, 128, 64, 48, 32, 16)
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Get-DibBytes {
    <#
    .SYNOPSIS
        Devuelve una entrada DIB de 32 bits (BITMAPINFOHEADER + píxeles XOR +
        máscara AND) a partir de un mapa de bits.
    #>
    param(
        [Parameter(Mandatory)]
        [System.Drawing.Bitmap]$Bitmap
    )

    $width = $Bitmap.Width
    $height = $Bitmap.Height
    $stride = $width * 4

    $rect = New-Object System.Drawing.Rectangle 0, 0, $width, $height
    $locked = $Bitmap.LockBits(
        $rect,
        [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    try
    {
        $pixels = New-Object byte[] ($stride * $height)
        [System.Runtime.InteropServices.Marshal]::Copy($locked.Scan0, $pixels, 0, $pixels.Length)
    }
    finally
    {
        $Bitmap.UnlockBits($locked)
    }

    # La máscara AND tiene una fila por píxel, rellena a múltiplo de 32 bits.
    # Va toda a cero: la transparencia la lleva el canal alfa de los píxeles.
    $maskStride = [int]([Math]::Ceiling($width / 32.0) * 4)
    $maskSize = $maskStride * $height

    $dib = New-Object byte[] (40 + $pixels.Length + $maskSize)

    # BITMAPINFOHEADER: la altura es doble porque el DIB incluye la máscara.
    [BitConverter]::GetBytes([int]40).CopyTo($dib, 0)
    [BitConverter]::GetBytes([int]$width).CopyTo($dib, 4)
    [BitConverter]::GetBytes([int]($height * 2)).CopyTo($dib, 8)
    [BitConverter]::GetBytes([int16]1).CopyTo($dib, 12)
    [BitConverter]::GetBytes([int16]32).CopyTo($dib, 14)
    [BitConverter]::GetBytes([int]0).CopyTo($dib, 16)
    [BitConverter]::GetBytes([int]($pixels.Length + $maskSize)).CopyTo($dib, 20)

    # Los píxeles se guardan de abajo arriba.
    $offset = 40
    for ($row = $height - 1; $row -ge 0; $row--)
    {
        [Array]::Copy($pixels, $row * $stride, $dib, $offset, $stride)
        $offset += $stride
    }

    return $dib
}

function New-Entry {
    <#
    .SYNOPSIS
        Devuelve la entrada de un tamaño concreto: PNG a partir de 256 px y DIB
        de 32 bits por debajo.
    #>
    param(
        [Parameter(Mandatory)]
        [System.Drawing.Image]$Image,

        [Parameter(Mandatory)]
        [int]$Size
    )

    $bitmap = New-Object System.Drawing.Bitmap $Size, $Size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    try
    {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try
        {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $graphics.Clear([System.Drawing.Color]::Transparent)
            $graphics.DrawImage($Image, 0, 0, $Size, $Size)
        }
        finally
        {
            $graphics.Dispose()
        }

        if ($Size -ge 256)
        {
            $stream = New-Object System.IO.MemoryStream
            try
            {
                $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
                return $stream.ToArray()
            }
            finally
            {
                $stream.Dispose()
            }
        }

        return Get-DibBytes -Bitmap $bitmap
    }
    finally
    {
        $bitmap.Dispose()
    }
}

$sourcePath = (Resolve-Path -LiteralPath $Source).Path
$outputPath = [System.IO.Path]::GetFullPath($Output)

$image = [System.Drawing.Image]::FromFile($sourcePath)
try
{
    $entries = @()
    foreach ($size in $Sizes)
    {
        $entries += , @{
                Size = $size
                Data = New-Entry -Image $image -Size $size
            }
    }
}
finally
{
    $image.Dispose()
}

# ICONDIR + ICONDIRENTRY + datos de cada entrada.
$header = New-Object byte[] 6
[BitConverter]::GetBytes([int16]0).CopyTo($header, 0)
[BitConverter]::GetBytes([int16]1).CopyTo($header, 2)
[BitConverter]::GetBytes([int16]$entries.Count).CopyTo($header, 4)

$offset = 6 + (16 * $entries.Count)
$directory = New-Object byte[] (16 * $entries.Count)
for ($index = 0; $index -lt $entries.Count; $index++)
{
    $entry = $entries[$index]
    $slot = $index * 16

    # En el directorio, 256 se escribe como 0.
    $dimension = 0
    if ($entry.Size -lt 256)
    {
        $dimension = $entry.Size
    }

    $directory[$slot] = [byte]$dimension
    $directory[$slot + 1] = [byte]$dimension
    [BitConverter]::GetBytes([int16]1).CopyTo($directory, $slot + 4)
    [BitConverter]::GetBytes([int16]32).CopyTo($directory, $slot + 6)
    [BitConverter]::GetBytes([int]$entry.Data.Length).CopyTo($directory, $slot + 8)
    [BitConverter]::GetBytes([int]$offset).CopyTo($directory, $slot + 12)

    $offset += $entry.Data.Length
}

$stream = New-Object System.IO.MemoryStream
try
{
    $stream.Write($header, 0, $header.Length)
    $stream.Write($directory, 0, $directory.Length)
    foreach ($entry in $entries)
    {
        $stream.Write($entry.Data, 0, $entry.Data.Length)
    }

    [System.IO.File]::WriteAllBytes($outputPath, $stream.ToArray())
}
finally
{
    $stream.Dispose()
}

Write-Host "Icono generado: $outputPath ($((Get-Item -LiteralPath $outputPath).Length) bytes, $($entries.Count) entradas)"
