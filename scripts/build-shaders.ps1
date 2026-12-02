# Compiles shaders/kernels, primitives, terrain, selftest, fma, basins and transfer (.slang) into
# one SPIR-V module per floating-point variant. Output goes to shaders/bin/ (git-ignored).
#
#   default     : slangc -fp-mode default          (no NoContraction; drivers may fuse)
#   fast        : slangc -fp-mode fast
#   precise     : slangc -fp-mode precise          (NoContraction on every float op)
#   precise-dp  : precise + -denorm-mode-fp32 preserve (SPIR-V DenormPreserve 32)
#   precise-la  : precise + -DBX_LOG_ARRAY (kernels only): the log tables as arrays
#                 instead of select trees; same bits, faster on AMD, slower on NVIDIA
#   audit       : precise + -DBX_AUDIT (the hardware estimates stay out of line,
#                 so the SPIR-V audit can exempt exactly them; not for timing)
#
# Every variant except default and fast is then patched to declare
# RoundingModeRTE 32 on every entry point (scripts/Add-SpirvRte.ps1, RULES.md §2).
#
# selftest is always compiled with -DBX_AUDIT: its kernel runs once, and the
# device self-test refuses a module that does not pass the audit.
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
    'audit'      = @('-fp-mode', 'precise', '-DBX_AUDIT')
    'precise-la' = @('-fp-mode', 'precise')
}

& $Slangc -v
. (Join-Path $PSScriptRoot 'Add-SpirvRte.ps1')
foreach ($src in @('kernels', 'primitives', 'terrain', 'selftest', 'fma', 'basins', 'transfer', 'madtie', 'shapes')) {
    foreach ($name in $variants.Keys) {
        $spv = Join-Path $out "$src.$name.spv"
        $args = @((Join-Path $root "shaders/$src.slang"), '-I', (Join-Path $root 'slang'), '-I', (Join-Path $root 'shaders/lib'),
                  '-target', 'spirv', '-fvk-use-entrypoint-name') + $variants[$name] + @('-o', $spv)
        if ($src -eq 'selftest' -and $name -ne 'audit') { $args += '-DBX_AUDIT' }
        if ($name -eq 'precise-la') {
            if ($src -ne 'kernels') { continue }
            $args += '-DBX_LOG_ARRAY'
        }
        & $Slangc @args
        if ($LASTEXITCODE -ne 0) { throw "slangc failed for $src / $name" }
        # Every variant with NoContraction also declares RoundingModeRTE (RULES.md §2);
        # default and fast stay as slangc writes them (measurement controls).
        if ($name -ne 'default' -and $name -ne 'fast') { Add-SpirvRte -Path $spv }
        Write-Host "built $spv"
    }
}

# madtie (multiply-add ties in large kernels): also precise without any float
# controls, as a control for tools/BitExactCheck `madtie`.
foreach ($m in 'madtie', 'shapes') {
    $spv = Join-Path $out "$m.precise-nofc.spv"
    & $Slangc (Join-Path $root "shaders/$m.slang") -I (Join-Path $root 'slang') -target spirv -fvk-use-entrypoint-name -fp-mode precise -o $spv
    if ($LASTEXITCODE -ne 0) { throw "slangc failed for $m / precise-nofc" }
    Write-Host "built $spv"
}

# Audit fixtures: shaders that must fail tools/BitExactCheck `audit` (precise),
# and one control that passes with precise and fails without it.
$auditOut = Join-Path $out 'audit'
New-Item -ItemType Directory -Force $auditOut | Out-Null
foreach ($f in Get-ChildItem (Join-Path $root 'shaders/audit/*.slang')) {
    foreach ($mode in @('precise', 'default')) {
        if ($mode -eq 'default' -and $f.BaseName -notlike 'good_*') { continue }
        $spv = Join-Path $auditOut "$($f.BaseName).$mode.spv"
        & $Slangc $f.FullName -I (Join-Path $root 'slang') -target spirv -fvk-use-entrypoint-name -fp-mode $mode -o $spv
        if ($LASTEXITCODE -ne 0) { throw "slangc failed for $($f.Name)" }
        if ($mode -eq 'precise') { Add-SpirvRte -Path $spv }
    }
}
Write-Host "built audit fixtures in $auditOut"

# Size fixture: tools/BitExactCheck `spvstats` must find the function that is
# inlined or called five times; built without and with debug info (-g).
$sizeOut = Join-Path $out 'size'
New-Item -ItemType Directory -Force $sizeOut | Out-Null
foreach ($g in @('', '-g')) {
    $spv = Join-Path $sizeOut "copies.precise$g.spv"
    $args = @((Join-Path $root 'shaders/size/copies.slang'), '-target', 'spirv', '-fvk-use-entrypoint-name', '-fp-mode', 'precise', '-o', $spv)
    if ($g) { $args += '-g' }
    & $Slangc @args
    if ($LASTEXITCODE -ne 0) { throw "slangc failed for size/copies$g" }
    Add-SpirvRte -Path $spv
}
Write-Host "built size fixtures in $sizeOut"

# Poison check fixtures: tools/BitExactCheck `poison-fixtures` must report bad_*
# (results that depend on uninitialised locals) and pass good_*.
$poisonOut = Join-Path $out 'poison'
New-Item -ItemType Directory -Force $poisonOut | Out-Null
foreach ($f in Get-ChildItem (Join-Path $root 'shaders/poison/*.slang')) {
    $spv = Join-Path $poisonOut "$($f.BaseName).precise.spv"
    & $Slangc $f.FullName -I (Join-Path $root 'slang') -target spirv -fvk-use-entrypoint-name -fp-mode precise -o $spv
    if ($LASTEXITCODE -ne 0) { throw "slangc failed for $($f.Name)" }
    Add-SpirvRte -Path $spv
}
Write-Host "built poison fixtures in $poisonOut"
