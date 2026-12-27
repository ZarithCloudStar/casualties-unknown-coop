param(
    [string]$SlotCopy,
    $Sample558='build/ui-fix-regression/three-new-final/build/evidence/codex-three-new/drop/save',
    $Sample556='F:/cu-port/review/inv-test-old-save/slots/slot1/99fa26f763b64037b82a66eef0f073bb',
    [string]$GamePath='D:\steam\steamapps\common\Casualties Unknown'
)
if (!$PSBoundParameters.ContainsKey('Sample558') -and !(Test-Path "$PSScriptRoot/../$Sample558/save.sv")) {
    $Sample558 = "$PSScriptRoot/../../../evidence/closeout-drop6/drop/save"
}
$Name='OfficialSaveTests'
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $repo
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.CSharp.dll"
$runtime=Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' -Directory |
    Where-Object Name -Like '8.0.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$runtime) { throw '.NET runtime 8 required.' }
$out=Join-Path $repo "build\coop4-tests\$Name\$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $out | Out-Null
$refs=[Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach ($f in Get-ChildItem $runtime.FullName -File -Filter '*.dll') {
    try { [Reflection.AssemblyName]::GetAssemblyName($f.FullName) | Out-Null }
    catch [BadImageFormatException] { continue }
    $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($f.FullName))
}
& {
    $json=Join-Path $GamePath 'CasualtiesUnknown_Data\Managed\Newtonsoft.Json.dll'
    $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($json))
    Copy-Item -LiteralPath $json -Destination $out
}
$parse=[Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithPreprocessorSymbols([string[]]@('FULLGAME'))
$trees=[Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($entry in @('scripts/OfficialSaveTests.cs','ScavPrototypeMP/Extras/AtomicCheckpoint.cs','ScavPrototypeMP/Compatibility/LegacyMigration.cs','ScavPrototypeMP/Compatibility/OfficialSlots.cs','ScavPrototypeMP/UI/SlotPicker.cs')) {
    $path=(Resolve-Path $entry).Path
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path),$parse,$path))
}
$opt=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::ConsoleApplication)
$c=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($Name,$trees,$refs,$opt)
$dll=Join-Path $out "$Name.dll"
$stream=[IO.File]::Create($dll)
try {
    $result=$c.Emit($stream)
    if (!$result.Success) { throw (($result.Diagnostics | Where-Object Severity -eq Error) -join [Environment]::NewLine) }
} finally { $stream.Dispose() }
'{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' |
    Set-Content -LiteralPath (Join-Path $out "$Name.runtimeconfig.json") -Encoding utf8
& dotnet $dll $out (Join-Path $repo 'build/coop4-ShipFullgame/CasualtiesMP.dll') $Sample558 $Sample556 $GamePath $SlotCopy
if ($LASTEXITCODE) { throw 'Official save tests failed.' }
