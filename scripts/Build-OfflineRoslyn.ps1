param([ValidateSet('ShipFullgame','PlaytestFullgame')][string]$Configuration, [switch]$SpectatorBaseline, [string]$GamePath = 'D:\steam\steamapps\common\Casualties Unknown')
# SDK-less fallback. Uses PowerShell's compiler and the repository's existing
# generated assembly metadata/package cache. Does not replace the normal SDK build.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME\Microsoft.CodeAnalysis.CSharp.dll"
$project = Join-Path $repo 'ScavPrototypeMP'
$meta = Join-Path $repo 'build\artifacts\CasualtiesTogether\obj'
if (!(Test-Path "$meta\project.assets.json")) {
    $meta = Join-Path $repo '..\..\artifacts\CasualtiesTogether\obj'
}
$obj = Join-Path $meta $Configuration
$output = Join-Path $repo "build\coop4-$Configuration"
if ($SpectatorBaseline) { $output = Join-Path $repo "build\spectator-tests\baseline-build-$Configuration" }
New-Item -ItemType Directory -Force $output | Out-Null
[xml]$buildProps = Get-Content (Join-Path $repo 'Directory.Build.props') -Raw
$versions = $buildProps.Project.PropertyGroup | Where-Object { $_.ModVersion }
$version = [string]$versions.ModVersion
@"
namespace Together;
public static class BuildInfo {
    public const string MOD_VERSION = "$version";
    public const string NETWORK_VERSION = "$($versions.NetworkVersion)";
    public const string UPDATE_VERSION = "$($versions.UpdateReleaseVersion)";
}
"@ | Set-Content -LiteralPath (Join-Path $output 'BuildInfo.cs') -Encoding utf8
$numeric = $version.Split('-')[0]
$plugin = [IO.File]::ReadAllText("$obj\MyPluginInfo.cs") -replace '(?<=PLUGIN_VERSION = ")[^"]+', $numeric
[IO.File]::WriteAllText("$output\MyPluginInfo.cs",$plugin)
$assemblyInfoPath = Join-Path $obj 'CasualtiesTogether.AssemblyInfo.cs'
$assemblyInfo = [IO.File]::ReadAllText($assemblyInfoPath) -replace '(?<=VersionAttribute\(")\d+\.\d+\.\d+\.\d+(?="\))', "$numeric.0"
$assemblyInfo = $assemblyInfo -replace '(?<=AssemblyInformationalVersionAttribute\(")[^"]+(?="\))', $version
$assemblyInfo = $assemblyInfo -replace '(?m)^\[assembly: System\.Reflection\.AssemblyConfigurationAttribute\("[^"]*"\)\]\s*\r?\n', ''
[IO.File]::WriteAllText((Join-Path $output 'CasualtiesTogether.AssemblyInfo.cs'), $assemblyInfo)
$defines = @('CASUALTIESTOGETHER','FULLGAME','RELEASE','MP_GAMEMODES','UNITY_2018_3_OR_NEWER','UNITY_2019_1_OR_NEWER','UNITY_5_3_OR_NEWER','UNITY_2018_4_OR_NEWER')
if ($Configuration -eq 'PlaytestFullgame') { $defines += @('TESTING','PLAYTEST','PRERELEASE') }
$options = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithLanguageVersion([Microsoft.CodeAnalysis.CSharp.LanguageVersion]::Preview).WithPreprocessorSymbols([string[]]$defines)
$trees = [Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
$sourceFiles = @(Get-ChildItem $project -Recurse -Filter '*.cs' | Where-Object { $_.FullName -notmatch '[\\/]obj[\\/]|[\\/]bin[\\/]|Optimizinator[\\/]Evidence[\\/]archived[\\/]EvidenceBag.cs$' })
$sourceFiles += @(Get-Item "$output\BuildInfo.cs", "$output\MyPluginInfo.cs", "$output\CasualtiesTogether.AssemblyInfo.cs", "$obj\CasualtiesTogether.IgnoresAccessChecksTo.cs")
$assets = Get-Content (Join-Path $meta 'project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
$cache = @($assets.packageFolders.Keys)[0]
$paths = @{}
foreach ($entry in $assets.targets['.NETStandard,Version=v2.1'].GetEnumerator()) {
    $library = Join-Path $cache $assets.libraries[$entry.Key].path
    foreach ($relative in $entry.Value.compile.Keys) {
        if ($relative.EndsWith('.dll') -and (!$entry.Key.StartsWith('System.') -or $entry.Key.StartsWith('System.Runtime.CompilerServices.Unsafe/'))) { $path = Join-Path $library $relative; $paths[[IO.Path]::GetFileName($path)] = $path }
    }
    foreach ($relative in $entry.Value.contentFiles.Keys) {
        if ($entry.Value.contentFiles[$relative].buildAction -eq 'Compile') { $sourceFiles += Get-Item (Join-Path $library $relative) }
    }
}
foreach ($file in $sourceFiles) {
    # Compile the preserved six original spectator/ownership sources without
    # reverting or modifying the working tree or the final DLL output.
    if ($SpectatorBaseline) {
        if ($file.Name -eq 'SpectatorPatches.cs') { continue }
        $original = Join-Path $repo ('build\spectator-tests\original-source\' + $file.Name)
        if (Test-Path -LiteralPath $original) { $file = Get-Item -LiteralPath $original }
    }
    $trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName), $options, $file.FullName))
}
# Unity's framework facade set is used, never PowerShell's .NET runtime refs.
$game = $GamePath
$managed = Join-Path $game 'CasualtiesUnknown_Data\Managed'
# Fullgame must share the game's own Steamworks dispatcher. The standalone
# Steamworks.NET assembly has a second CallbackDispatcher over the same native
# event queue, so whichever dispatcher runs first can consume an incoming
# SteamNetConnectionStatusChanged callback before the mod sees it.
$isFullgame = $Configuration -in @('ShipFullgame','PlaytestFullgame')
$managedSkip = if ($isFullgame) { @() } else { @('com.rlabrecque.steamworks.net.dll') }
foreach ($file in Get-ChildItem $managed -Recurse -Filter '*.dll' | Where-Object Name -NotIn $managedSkip) { $paths[$file.Name] = $file.FullName }
$libsSkip = @('opus.dll','steam_api64.dll')
if ($isFullgame) { $libsSkip += @('Steamworks.NET.dll','com.rlabrecque.steamworks.net.dll') }
foreach ($file in Get-ChildItem (Join-Path $repo 'libs\dlls') -Filter '*.dll' | Where-Object Name -NotIn $libsSkip) { $paths[$file.Name] = $file.FullName }
# Match the project's nested CUCoreLib reference used by the skin sources.
$paths['CUCoreLib.dll'] = Join-Path $repo 'libs\dlls\CUCoreLib\CUCoreLib.dll'
foreach ($file in Get-ChildItem (Join-Path $game 'BepInEx\core') -Filter '*.dll' | Where-Object Name -NE '0Harmony20.dll') {
    $paths[$file.Name] = $file.FullName
}
Add-Type -Path (Join-Path $game 'BepInEx\core\Mono.Cecil.dll')
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$managed\Assembly-CSharp.dll")
try {
    if (!($assembly.MainModule.GetType('SaveSystem').Fields.Name -contains 'runToLoad')) { throw 'Expected game 1.1' }
    foreach ($t in $assembly.MainModule.GetTypes()) {
        if ($t.IsNested) { $t.IsNestedPublic = $true } elseif ($t.Name -ne '<Module>') { $t.IsPublic = $true }
        foreach ($m in $t.Methods) { $m.IsPublic = $true }
        foreach ($f in $t.Fields) { if ($t.Events.Name -notcontains $f.Name) { $f.IsPublic = $true } }
    }
    $paths['Assembly-CSharp.dll'] = "$output\Assembly-CSharp.dll"
    $assembly.Write($paths['Assembly-CSharp.dll'])
} finally { $assembly.Dispose() }
$refs = [Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
foreach ($path in $paths.Values) { $refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path)) }
$compileOptions = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).WithDeterministic($true).WithAllowUnsafe($true).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
$compilation = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('CasualtiesMP', $trees, $refs, $compileOptions)
$resources = [Collections.Generic.List[Microsoft.CodeAnalysis.ResourceDescription]]::new()
[xml]$xml = Get-Content (Join-Path $project 'CasualtiesTogether.csproj') -Raw
foreach ($resource in $xml.Project.ItemGroup.EmbeddedResource) {
    if (!$resource.Include) { continue }
    $resourcePath = Join-Path $project $resource.Include
    # Match MSBuild LogicalName metadata. The skin menu depends on the
    # explicit body_sprite_replacer.resources.spritereplacer1.png name.
    $logicalName = [string]$resource.LogicalName
    if ([string]::IsNullOrWhiteSpace($logicalName)) {
        $name = 'Together.' + $resource.Include.Replace('\','.').Replace('/','.')
    } else {
        $name = $logicalName
    }
    $factory = [Func[IO.Stream]]{ [IO.File]::OpenRead($resourcePath) }.GetNewClosure()
    $resources.Add([Microsoft.CodeAnalysis.ResourceDescription]::new($name, $factory, $true))
}
$stream = [IO.File]::Create((Join-Path $output 'CasualtiesMP.dll'))
try { $result = $compilation.Emit($stream, $null, $null, $null, $resources) }
finally { $stream.Dispose() }
$diagnostics = @($result.Diagnostics | Where-Object Severity -eq 'Error' | ForEach-Object ToString)
[IO.File]::WriteAllLines((Join-Path $output 'errors.log'), [string[]]$diagnostics)
if (!$result.Success) { $diagnostics | Select-Object -First 12; throw "Offline compile failed: $Configuration; see errors.log" }

# Hard guard: fullgame must bind to the game's own Steamworks wrapper. Shipping
# the standalone Steamworks.NET alongside it creates a second callback dispatcher
# and randomly steals SteamNetConnectionStatusChanged from the mod.
if ($isFullgame) {
    Add-Type -Path (Join-Path $game 'BepInEx\core\Mono.Cecil.dll')
    $built = Join-Path $output 'CasualtiesMP.dll'
    $asm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($built)
    $native = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$managed\Assembly-CSharp.dll")
    try {
        $refNames = @($asm.MainModule.AssemblyReferences | ForEach-Object Name)
        $targets = 0
        foreach ($type in $asm.MainModule.GetTypes()) {
            foreach ($attr in $type.CustomAttributes) {
                if ($attr.AttributeType.Name -ne 'HarmonyPatch' -or $attr.ConstructorArguments.Count -lt 2) { continue }
                $owner = $attr.ConstructorArguments[0].Value
                $method = $attr.ConstructorArguments[1].Value
                if ($owner.Scope.Name -ne 'Assembly-CSharp' -or $method -isnot [string]) { continue }
                $target = $native.MainModule.GetType($owner.FullName)
                if ($target.Methods.Name -notcontains $method -and $target.Properties.Name -notcontains $method) {
                    throw "Missing game patch target $owner.$method ($type)"
                }
                $targets++
            }
        }
        "Verified $targets direct game patch target names."
    } finally { $native.Dispose(); $asm.Dispose() }
    if ($refNames -match '^CuSave') { throw 'Legacy save dependency' }
    if ($refNames -contains 'Steamworks.NET') {
        throw "Fullgame build referenced standalone Steamworks.NET; use com.rlabrecque.steamworks.net. See bugfix6/bugfix8 callback-dispatcher fix."
    }
    if ($refNames -notcontains 'com.rlabrecque.steamworks.net') {
        throw "Fullgame build did not reference the game's com.rlabrecque.steamworks.net assembly."
    }
}
"$Configuration Roslyn compile: 0 errors; $output (offline Roslyn)"
