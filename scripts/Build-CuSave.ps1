# Called by the offline Roslyn builds with their already-verified Unity references.
param([string]$Repo, [string]$OutputRoot, [string]$Obj, [hashtable]$Paths, $ParseOptions, [string]$AttributeSource)
$ErrorActionPreference = 'Stop'
$opt = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new(
    [Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithDeterministic($true).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
function Publish-CuAssembly([string]$Name,[string[]]$Sources,[string[]]$Dependencies) {
    $trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
    foreach ($file in $Sources) {
        $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file),$ParseOptions,$file))
    }
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText('[assembly:System.Reflection.AssemblyVersion("1.0.0.0")] [assembly:System.Reflection.AssemblyInformationalVersion("1.0.0")]',$ParseOptions))
    $refs = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
    foreach ($ref in ($Dependencies | Sort-Object -Unique)) {
        $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($ref))
    }
    $c = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create($Name, $trees, $refs, $opt)
    $buffer = [IO.MemoryStream]::new()
    try {
        $r = $c.Emit($buffer)
        if (!$r.Success) { throw (($r.Diagnostics | Where-Object Severity -eq Error) -join [Environment]::NewLine) }
        $target = Join-Path $OutputRoot "$Name.dll"
        [IO.File]::WriteAllBytes($target,$buffer.ToArray())
    } finally { $buffer.Dispose() }
    "$Name 1.0.0: 0 errors"
}
$contract = Join-Path $Repo 'CuSave.Contracts\Contracts.cs'
Publish-CuAssembly 'CuSave.Contracts' @($contract) @($Paths['mscorlib.dll'])
$api = Join-Path $OutputRoot 'CuSave.Contracts.dll'
$plugin = @(Join-Path $Repo 'CuSave\Plugin.cs')
$plugin += @(Get-ChildItem (Join-Path $Repo 'CuSave\Shared') -File -Filter '*.cs' | Sort-Object Name | ForEach-Object FullName)
$plugin += @($AttributeSource,(Join-Path $Obj 'CasualtiesTogether.IgnoresAccessChecksTo.cs'))
$dependencies = @($api)
foreach ($name in $Paths.Keys) {
    if ($name -match '^(mscorlib|netstandard|System(\..*)?|BepInEx|0Harmony|Unity.*|Assembly-CSharp|Newtonsoft.Json|TMPro)\.dll$') {
        $dependencies += $Paths[$name]
    }
}
Publish-CuAssembly 'CuSave' $plugin $dependencies
