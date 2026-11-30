# Adds the execution mode RoundingModeRTE 32 (and the capability
# RoundingModeRTE) to every entry point of a SPIR-V module, in place.
#
# Why: with no float-controls execution mode, AMD's LLPC compiler turned
# int(floor(x + 0.5)) into one conversion that skips the rounding of x + 0.5
# (Radeon 880M and RX 9070 XT, round 7, RULES.md §2). Declaring any float
# control stopped it; RoundingModeRTE is the one every device seen so far
# supports (shaderRoundingModeRTEFloat32) and the one that states what the
# library assumes. slangc has no option for it, so builds patch the output.
#
#   ./scripts/Add-SpirvRte.ps1 a.spv [b.spv ...]
#   . ./scripts/Add-SpirvRte.ps1; Add-SpirvRte -Path a.spv
#
# Idempotent: entry points that already declare it are left alone. Modules
# below SPIR-V 1.4 also get OpExtension "SPV_KHR_float_controls".
param([string[]]$Path)

function Add-SpirvRte {
    param([Parameter(Mandatory)][string[]]$Path)
    foreach ($p in $Path) {
        $bytes = [System.IO.File]::ReadAllBytes($p)
        $w = [uint32[]]::new($bytes.Length / 4)
        [System.Buffer]::BlockCopy($bytes, 0, $w, 0, $bytes.Length)
        if ($w.Length -lt 5 -or $w[0] -ne 0x07230203) { throw "$p is not SPIR-V" }
        $lastCap = 0; $lastExt = 0; $lastMode = 0; $hasCap = $false; $hasExt = $false
        $entries = [System.Collections.Generic.List[uint32]]::new()
        $done = [System.Collections.Generic.HashSet[uint32]]::new()
        $i = 5
        while ($i -lt $w.Length) {
            $op = $w[$i] -band 0xFFFF; $n = $w[$i] -shr 16
            if ($n -eq 0) { throw "$p is malformed" }
            switch ($op) {
                17 { $lastCap = $i + $n; if ($w[$i + 1] -eq 4467) { $hasCap = $true } }
                10 {
                    $lastExt = $i + $n
                    $s = [System.Text.Encoding]::ASCII.GetString($bytes, 4 * ($i + 1), 4 * ($n - 1)).TrimEnd([char]0)
                    if ($s -eq 'SPV_KHR_float_controls') { $hasExt = $true }
                }
                15 { [void]$entries.Add($w[$i + 2]); $lastMode = $i + $n }
                16 {
                    $lastMode = $i + $n
                    if ($n -ge 4 -and $w[$i + 2] -eq 4462 -and $w[$i + 3] -eq 32) { [void]$done.Add($w[$i + 1]) }
                }
                331 { $lastMode = $i + $n }
            }
            $i += $n
        }
        if ($entries.Count -eq 0) { throw "$p has no entry point" }
        $todo = @($entries | Where-Object { -not $done.Contains($_) })
        if ($todo.Count -eq 0) { continue }
        $out = [System.Collections.Generic.List[uint32]]::new($w.Length + 8 + 4 * $todo.Count)
        for ($i = 0; $i -lt $w.Length; $i++) {
            if ($i -eq $lastCap -and -not $hasCap) { $out.Add(0x00020011); $out.Add(4467) }
            if ($i -eq ($(if ($lastExt) { $lastExt } else { $lastCap })) -and -not $hasExt -and $w[1] -lt 0x00010400) {
                $name = [System.Text.Encoding]::ASCII.GetBytes('SPV_KHR_float_controls')   # 22 chars + NUL, padded to 6 words
                $pad = [byte[]]::new(24); [System.Array]::Copy($name, $pad, $name.Length)
                $out.Add(0x0007000A)
                for ($k = 0; $k -lt 6; $k++) { $out.Add([System.BitConverter]::ToUInt32($pad, 4 * $k)) }
            }
            if ($i -eq $lastMode) { foreach ($e in $todo) { $out.Add(0x00040010); $out.Add($e); $out.Add(4462); $out.Add(32) } }
            $out.Add($w[$i])
        }
        $arr = $out.ToArray()
        $ob = [byte[]]::new(4 * $arr.Length)
        [System.Buffer]::BlockCopy($arr, 0, $ob, 0, $ob.Length)
        [System.IO.File]::WriteAllBytes($p, $ob)
    }
}

if ($Path) { Add-SpirvRte -Path $Path }
