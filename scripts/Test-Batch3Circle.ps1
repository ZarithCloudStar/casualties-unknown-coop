$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$src=Get-Content "$PSScriptRoot/../ScavPrototypeMP/Patches/WorldGenerationPatches.cs" -Raw
$patch=[regex]::Match($src,'(?s)public static class WorldGenerationGenerateBlockCirclePatch .*?\n}').Value
Add-Type -TypeDefinition $patch
[bool]$outer=$false
[bool]$inner=$false
[WorldGenerationGenerateBlockCirclePatch]::Prefix($true,[ref]$outer)
try {
    [WorldGenerationGenerateBlockCirclePatch]::Prefix($false,[ref]$inner)
    if([WorldGenerationGenerateBlockCirclePatch]::doing_autoUpdateChunk){throw 'inner flag'}
    [WorldGenerationGenerateBlockCirclePatch]::Finalizer($inner)
    if(![WorldGenerationGenerateBlockCirclePatch]::doing_autoUpdateChunk){throw 'nested flag lost'}
    throw 'simulated original exception'
} catch {
    if($_.Exception.Message -ne 'simulated original exception'){throw}
} finally { [WorldGenerationGenerateBlockCirclePatch]::Finalizer($outer) }
if([WorldGenerationGenerateBlockCirclePatch]::doing_autoUpdateChunk){throw 'flag leaked'}
'PASS nested circle and exception cleanup'
