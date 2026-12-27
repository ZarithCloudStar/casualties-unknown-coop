param([ValidateSet('ShipFullgame','PlaytestFullgame')]$Configuration='ShipFullgame',[string]$GamePath='build/feedback-refs')
$ErrorActionPreference='Stop'
Add-Type -Path "$GamePath/BepInEx/core/Mono.Cecil.dll"
$repo=Split-Path $PSScriptRoot -Parent
$asm=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$repo/build/coop4-$Configuration/CasualtiesMP.dll")
try {
    $all=$asm.MainModule.GetTypes()
    $template=($all | Where-Object FullName -eq 'Together.Multiplayer/HandleMessageDelegate').Methods |
        Where-Object Name -eq Invoke
    if (!$template) { throw 'Missing HandleMessageDelegate' }
    $expected=$template.Parameters.ParameterType.FullName -join ','
    $failures=0
    $count=0
    foreach ($method in $all.Methods) {
        if (!$method.HasCustomAttributes -or !($method.CustomAttributes.AttributeType.Name -match '^(Client|Server)ReceiverAttribute$')) { continue }
        $count++
        if (!$method.IsStatic -or $method.ReturnType.FullName -ne $template.ReturnType.FullName -or
            ($method.Parameters.ParameterType.FullName -join ',') -ne $expected) {
            $failures++
            "FAIL $($method.FullName) expected static void ($expected)"
        }
    }
    "T21 $Configuration checked $count receiver signatures, $failures incompatible"
    if (!$count -or $failures) {exit 1}
} finally { $asm.Dispose() }
