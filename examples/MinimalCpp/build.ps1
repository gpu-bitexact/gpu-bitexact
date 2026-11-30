# Builds and runs the C++ example:
#   shaders.slang   -> shaders.spv    (slangc -fp-mode precise, then RoundingModeRTE: scripts/Add-SpirvRte.ps1)
#   reference.slang -> reference.cpp  (slangc -target cpp -fp-mode precise: the CPU reference)
#   main.cpp + reference.cpp -> minimal(.exe)  (clang++ or g++, -ffp-contract=off)
#
# Needs slangc and the Vulkan headers (Vulkan SDK) and a C++17 compiler.
# The executable loads the Vulkan loader at run time; no import library.
param([string]$Slangc = $env:SLANGC, [string]$Cxx = $env:CXX, [switch]$NoRun)

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$lib = Join-Path (Split-Path -Parent (Split-Path -Parent $here)) 'slang'
if (-not $Slangc) {
    if ($env:VULKAN_SDK -and (Test-Path (Join-Path $env:VULKAN_SDK 'Bin/slangc.exe'))) { $Slangc = Join-Path $env:VULKAN_SDK 'Bin/slangc.exe' }
    else { $Slangc = (Get-Command slangc -ErrorAction Stop).Source }
}
if (-not $Cxx) { foreach ($c in 'clang++', 'g++') { $g = Get-Command $c -ErrorAction SilentlyContinue; if ($g) { $Cxx = $g.Source; break } } }
if (-not $Cxx) { throw 'no C++ compiler (set CXX)' }
# Vulkan headers from the SDK: Include on Windows, include on Linux (the
# system headers may be too old for VK_KHR_shader_fma).
$incDir = if ($env:VULKAN_SDK) { @('Include', 'include') | ForEach-Object { Join-Path $env:VULKAN_SDK $_ } | Where-Object { Test-Path $_ } | Select-Object -First 1 }
[string[]]$inc = if ($incDir) { @('-I', $incDir) } else { @() }

# Compiler temporaries next to the example, not in the system temp directory.
$work = Join-Path $here 'obj'
New-Item -ItemType Directory -Force $work | Out-Null
$env:TMP = $work; $env:TEMP = $work

& $Slangc (Join-Path $here 'shaders.slang') -I $lib -target spirv -fvk-use-entrypoint-name -fp-mode precise -o (Join-Path $here 'shaders.spv')
if ($LASTEXITCODE -ne 0) { throw 'slangc (spirv) failed' }
# Declare RoundingModeRTE on every entry point (RULES.md §2; slangc has no option for it).
. (Join-Path (Split-Path -Parent (Split-Path -Parent $here)) 'scripts/Add-SpirvRte.ps1')
Add-SpirvRte -Path (Join-Path $here 'shaders.spv')
& $Slangc (Join-Path $here 'reference.slang') -I $lib -target cpp -fp-mode precise -o (Join-Path $here 'reference.cpp')
if ($LASTEXITCODE -ne 0) { throw 'slangc (cpp) failed' }

# The CPU reference must not contract a*b+c into an FMA: -ffp-contract=off.
# The Slang prelude defines MSVC-style *_s helpers that MinGW already has.
$defs = @('-DHAVE_WCSNLEN_S', '-DHAVE_STRNLEN_S', '-DHAVE_SPRINTF_S', '-DHAVE_SWPRINTF_S')
$exe = Join-Path $here ($(if ($IsWindows -or $env:OS -eq 'Windows_NT') { 'minimal.exe' } else { 'minimal' }))
[string[]]$extra = if ($IsWindows -or $env:OS -eq 'Windows_NT') { @('-static', '-pthread') } else { @('-ldl') }
& $Cxx -std=c++17 -O2 -ffp-contract=off @inc @defs -o $exe (Join-Path $here 'main.cpp') (Join-Path $here 'reference.cpp') @extra
if ($LASTEXITCODE -ne 0) { throw 'C++ build failed' }
Write-Host "built $exe"
if (-not $NoRun) {
    Push-Location $here
    try { & $exe } finally { Pop-Location }
    exit $LASTEXITCODE
}
