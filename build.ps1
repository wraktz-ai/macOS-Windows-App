# Compiles the shaders (if the Windows SDK is present) and publishes to .\app
# -Install also copies it to your user folder, keeping the settings that are already there.
param([switch]$SelfContained, [switch]$Install)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fxc = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\fxc.exe" -ErrorAction SilentlyContinue | Select-Object -Last 1
if ($fxc) {
    foreach ($n in 'LiquidGlass', 'MotionBlur') {
        & $fxc.FullName /nologo /T ps_3_0 /E main /O3 /Fo "Shaders\$n.ps" "Shaders\$n.hlsl"
        if ($LASTEXITCODE) { throw "Shader $n failed to compile" }
    }
}
$sc = if ($SelfContained) { 'true' } else { 'false' }
dotnet publish LiquidShell.csproj -c Release -r win-x64 --self-contained $sc -o app -v quiet -nologo
if ($LASTEXITCODE) { throw 'Build failed' }
Write-Host "Built: $PSScriptRoot\app\LiquidShell.exe"
if ($Install) {
    $to = Join-Path $HOME 'LiquidShell'
    New-Item -ItemType Directory -Force $to | Out-Null
    Get-ChildItem app -Exclude data | Copy-Item -Destination $to -Recurse -Force
    Write-Host "Installed: $to\LiquidShell.exe"
}
