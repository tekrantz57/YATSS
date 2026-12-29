[CmdletBinding()]
param([ValidateSet("Pico1","Pico2W","RadxaX4","All")][string]$Target = "Pico2W")

$ErrorActionPreference = "Stop"
$root = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
& (Join-Path $PSScriptRoot "Sync-ControllerCore.ps1") -Check
$cores = & arduino-cli core list --format json | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw "Cannot inspect Arduino cores." }
$pico = $cores.platforms | Where-Object { $_.id -eq "rp2040:rp2040" }
if (-not $pico -or $pico.installed_version -ne "6.3.1") {
    throw "Install rp2040:rp2040@6.3.1 using the Arduino-Pico package index; see YATSSPico/README.md."
}
foreach ($board in 'Pico1','Pico2W','RadxaX4') {
    if ($Target -ne 'All' -and $Target -ne $board) { continue }
    $fqbn = if ($board -eq 'Pico2W') { 'rp2040:rp2040:rpipico2w' } else { 'rp2040:rp2040:rpipico' }
    $flags = @()
    if ($board -eq 'RadxaX4') { $flags = @('--build-property','compiler.cpp.extra_flags=-DYATSS_RADXA_X4=1') }
    $build = Join-Path $root ".build\pico-$board"
    $output = Join-Path $root "artifacts\$board"
    & arduino-cli compile --fqbn $fqbn @flags --build-path $build (Join-Path $root "YATSSPico")
    if ($LASTEXITCODE -ne 0) { throw "$board firmware compilation failed." }
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    $name = switch ($board) {
        'Pico1' { 'YATSS-Pico-1-RP2040.uf2' }
        'Pico2W' { 'YATSS-Pico-2-W-RP2350.uf2' }
        'RadxaX4' { 'YATSS-Radxa-X4-RP2040.uf2' }
    }
    $uf2 = Join-Path $output $name
    Copy-Item -LiteralPath (Join-Path $build "YATSSPico.ino.uf2") -Destination $uf2
    if ($board -eq 'Pico2W') { Copy-Item -LiteralPath $uf2 -Destination (Join-Path $output "YATSSPico.ino.uf2") }
    Get-FileHash -LiteralPath $uf2 -Algorithm SHA256
    Write-Host "Compile only; no board flashed. UF2: $uf2"
}
