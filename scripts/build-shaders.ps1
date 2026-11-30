# Compiles shaders/kernels.slang, primitives.slang, terrain.slang and selftest.slang into
# one SPIR-V module per floating-point variant. Output goes to shaders/bin/ (git-ignored).
#
#   default     : slangc -fp-mode default          (no NoContraction; drivers may fuse)
#   fast        : slangc -fp-mode fast
#   precise     : slangc -fp-mode precise          (NoContraction on every float op)
#   precise-dp  : precise + -denorm-mode-fp32 preserve (SPIR-V DenormPreserve 32)
#
# slangc is taken from $env:SLANGC, else $env:VULKAN_SDK\Bin, else PATH.
param([string]$Slangc = $env:SLANGC)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Slangc) {
    if ($env:VULKAN_SDK -and (Test-Path (Join-Path $env:VULKAN_SDK 'Bin/slangc.exe'))) {
        $Slangc = Join-Path $env:VULKAN_SDK 'Bin/slangc.exe'
    } else {
        $Slangc = (Get-Command slangc -ErrorAction Stop).Source
    }
}
$out = Join-Path $root 'shaders/bin'
New-Item -ItemType Directory -Force $out | Out-Null

$variants = [ordered]@{
    'default'    = @('-fp-mode', 'default')
    'fast'       = @('-fp-mode', 'fast')
    'precise'    = @('-fp-mode', 'precise')
    'precise-dp' = @('-fp-mode', 'precise', '-denorm-mode-fp32', 'preserve')
}

& $Slangc -v
foreach ($src in @('kernels', 'primitives', 'terrain', 'selftest')) {
    foreach ($name in $variants.Keys) {
        $spv = Join-Path $out "$src.$name.spv"
        $args = @((Join-Path $root "shaders/$src.slang"), '-I', (Join-Path $root 'shaders/lib'),
                  '-target', 'spirv', '-fvk-use-entrypoint-name') + $variants[$name] + @('-o', $spv)
        & $Slangc @args
        if ($LASTEXITCODE -ne 0) { throw "slangc failed for $src / $name" }
        Write-Host "built $spv"
    }
}
