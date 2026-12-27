param([ValidateSet('ShipFullgame','PlaytestFullgame')]$Configuration='ShipFullgame', $GamePath='build/feedback-refs')
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
foreach ($file in @("$GamePath/BepInEx/core/BepInEx.dll","$GamePath/CasualtiesUnknown_Data/Managed/UnityEngine.CoreModule.dll","$repo/libs/dlls/LiteNetLib.dll")) {
    [Reflection.Assembly]::LoadFrom($file) | Out-Null
}
$dll = [Reflection.Assembly]::LoadFrom("$repo/build/coop4-$Configuration/CasualtiesMP.dll")
$pool = $dll.GetType('KrokV5Optimization.CompressPool', $true)
foreach ($format in 'Gzip','Deflate') {
    $busy = $pool.GetField($format+'Busy','NonPublic,Static')
    $method = if ($format -eq 'Gzip') {'Decompress'} else {'DecompressDeflate'}
    $decode = $dll.GetType('CasualtiesTogetherUtils.Util',$true).GetMethod($method)
    foreach ($size in 123,32MB,(32MB+1)) {
        $out = [IO.MemoryStream]::new()
        $type = if ($format -eq 'Gzip') {[IO.Compression.GZipStream]} else {[IO.Compression.DeflateStream]}
        $zip = $type::new($out,[IO.Compression.CompressionLevel]::Fastest,$true)
        $zip.Write([byte[]]::new($size),0,$size)
        $zip.Dispose()
        $data = $out.ToArray()
        $out.Dispose()
        foreach ($fallback in $false,$true) {
            $busy.SetValue($null,$fallback)
            try {
                foreach ($bad in $false,$true) {
                    $inputBytes = $data
                    if ($bad) { $inputBytes = [byte[]]@(255,255,255,255) }
                    $invalid = $bad -or $size -gt 32MB
                    try {
                        $bytes = $decode.Invoke($null,(,$inputBytes))
                        if ($invalid -or $bytes.Length -ne $size) { throw "Incorrect decode $format $fallback $size $bad" }
                    } catch {
                        if (!$invalid -or $_.Exception.GetBaseException() -isnot [IO.InvalidDataException]) { throw }
                    }
                }
            } finally { $busy.SetValue($null,$false) }
        }
        "PASS $format $size pooled and busy, valid and malformed"
    }
}
