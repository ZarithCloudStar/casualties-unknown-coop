# Disk-only production preflight, linked store, transaction and updater tests.
param([ValidateSet('SaveSlotStoreTests','UpdaterApplyTests')][string]$Name='SaveSlotStoreTests')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $repo
$folder=Join-Path $PSScriptRoot $Name
[xml]$xml=Get-Content -Raw (Join-Path $folder "$Name.csproj")
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.CSharp.dll"
$runtime=Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' -Directory |
    Where-Object Name -Like '8.0.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$runtime) { throw '.NET runtime 8 required.' }
$out=Join-Path $repo "build\cusave-tests\$Name\$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $out | Out-Null
$refs=[Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach ($f in Get-ChildItem $runtime.FullName -File -Filter '*.dll') {
    try { [Reflection.AssemblyName]::GetAssemblyName($f.FullName) | Out-Null }
    catch [BadImageFormatException] { continue }
    $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($f.FullName))
}
if ($Name -eq 'SaveSlotStoreTests') {
    $json='F:\cu-port\CU_102_B\CasualtiesUnknown_Data\Managed\Newtonsoft.Json.dll'
    $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($json))
    Copy-Item -LiteralPath $json -Destination $out
}
$parse=[Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithPreprocessorSymbols([string[]]@('FULLGAME'))
$trees=[Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach ($entry in $xml.Project.ItemGroup.Compile) {
    $path=(Resolve-Path -LiteralPath (Join-Path $folder $entry.Include)).Path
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
if ($Name -eq 'UpdaterApplyTests') {
    & dotnet $dll (Join-Path $out 'isolated-updater')
    if ($LASTEXITCODE -ne 0) { throw 'Offline updater tests failed.' }
} else {
    $plugin=Join-Path $repo 'build\cusave-Coop4-ShipFullgame\CasualtiesMP.dll'
    foreach ($sample in @('three-new-final','three-release')) {
        $fixture=Join-Path $repo "build\ui-fix-regression\$sample\build\evidence\codex-three-new\drop\save"
        & dotnet $dll (Join-Path $out $sample) $plugin $fixture
        if ($LASTEXITCODE -ne 0) { throw "Offline slot tests failed for $sample." }
    }
}
