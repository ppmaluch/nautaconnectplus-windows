# Regenerates assets/app.ico (and a PNG preview) from the glyph compiled into the app.
# Run with Windows PowerShell after building: powershell -File tools\IconGen\make-icon.ps1
param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$exe = Join-Path $root "src\NautaConnect.App\bin\$Configuration\net48\NautaConnectPlus.exe"
if (-not (Test-Path $exe)) {
    throw "Build the app first: dotnet build -c $Configuration"
}

# Load from bytes so the exe is not locked while the icon it embeds is rewritten.
$assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
$glyph = $assembly.GetType("NautaConnect.App.GlyphIcon")

$assets = Join-Path $root "assets"
New-Item -ItemType Directory -Force $assets | Out-Null
$glyph.GetMethod("SaveIco").Invoke($null, @([string](Join-Path $assets "app.ico")))
Write-Host "Wrote $(Join-Path $assets 'app.ico')"
