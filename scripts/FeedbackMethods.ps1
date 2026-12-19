# Compile production methods against small in-memory stand-ins for Unity and transport.
function Get-FeedbackMethod([string]$File, [string]$Name) {
    Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
    Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
    $options = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithPreprocessorSymbols([string[]]@('FULLGAME','MP_GAMEMODES'))
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText(
        (Get-Content "$PSScriptRoot/../ScavPrototypeMP/$File" -Raw), $options)
    $methods = $tree.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax] -and $_.Identifier.ValueText -eq $Name
    }
    if (!$methods) { throw "Cannot find $File $Name" }
    ($methods | ForEach-Object { $_.ToString() }) -join "`n"
}

# Use the real settings serializer, rooted only in the test's temporary directory.
function Get-FeedbackSettingsSource {
$config = Get-Content "$PSScriptRoot/../ScavPrototypeMP/Helpers/JsonConfig.cs" -Raw
return @"
using System.Linq;
$config
static class Application { public static string persistentDataPath; }
static class Time { public static float realtimeSinceStartup => 0; }
class MonoBehaviour {}
static class DedicatedServer { public static bool Active => false; public static string Root => throw new Exception(); }
static class log {
    public static void warn(string msg) => throw new Exception(msg);
    public static void error(string msg) => throw new Exception(msg);
}
static class Extensions {
    public static string ToStringInvariant(this float n) => n.ToString(CultureInfo.InvariantCulture);
}
"@.Replace('using CasualtiesTogetherUtils;', '').Replace('using UnityEngine;', '')
}
