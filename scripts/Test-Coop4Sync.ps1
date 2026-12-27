# Run each configuration in a fresh pwsh process so identical assembly names cannot alias.
param(
    [ValidateSet('ShipFullgame','PlaytestFullgame')][string]$Configuration = 'ShipFullgame',
    [string]$GamePath = 'D:\steam\steamapps\common\Casualties Unknown'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
foreach ($path in @(
    "$GamePath\BepInEx\core\BepInEx.dll",
    "$GamePath\CasualtiesUnknown_Data\Managed\UnityEngine.CoreModule.dll",
    "$repo\libs\dlls\LiteNetLib.dll"
)) { [Reflection.Assembly]::LoadFrom($path) | Out-Null }
$assembly = [Reflection.Assembly]::LoadFrom("$repo\build\coop4-$Configuration\CasualtiesMP.dll")
function Assert-CoopCheck([bool]$ok, [string]$label) {
    if (!$ok) { throw "$Configuration failed $label" }
    "PASS $Configuration $label"
}

$version = '5.5.11-Coop'
Assert-CoopCheck ($assembly.GetName().Version -eq [version]'5.5.11.0' -and
    [Together.MyPluginInfo]::PLUGIN_VERSION -eq '5.5.11' -and
    [Together.BuildInfo]::MOD_VERSION -eq $version -and [Together.BuildInfo]::UPDATE_VERSION -eq $version -and
    "V1.1.0_MPv$([Together.BuildInfo]::NETWORK_VERSION)" -eq 'V1.1.0_MPv5.5.11-Coop') 'assembly, plugin, update and protocol versions'
$compare = $assembly.GetType('Together.ReleaseUpdate', $true).GetMethod('Compare', [Reflection.BindingFlags]'NonPublic,Static')
Assert-CoopCheck ($compare.Invoke($null, @($version,'5.5.8-Coop4')) -gt 0 -and
    $compare.Invoke($null, @("v$version",$version)) -eq 0) 'recognize older Coop upgrade and same-version tag'
Assert-CoopCheck ([Together.CoopKeybinds]::as_dict['casualtiestogether_itemlink'] -eq [UnityEngine.KeyCode]::LeftControl) 'itemlink default'
foreach ($locale in 'EN','zh-CN','zh-TW','es-ES','ko-KR','ru-RU') {
    $stream = [IO.StreamReader]::new($assembly.GetManifestResourceStream("Together.assets.locale.$locale.json"))
    try { $strings = $stream.ReadToEnd() | ConvertFrom-Json -AsHashtable } finally { $stream.Dispose() }
    Assert-CoopCheck ($strings.casualtiestogether_gameset_casualtiestogether_itemlink -and
        $strings.casualtiestogether_p6_chat_item_help.Contains('{0}') -and
        $strings.casualtiestogether_p6_chat_item_shortcut.Contains('{0}')) "$locale itemlink label and hints"
}

# Exercise the shipped memcpy and compression methods, including a trailing ragdoll payload.
$actor = [Together.knetid]::new(123)
$session = [uint64]::MaxValue - 7ul
$packet = [Activator]::CreateInstance([Together.ClientToServer_NetBodySyncPacket])
$packet.Session = $session
$packet.Actor = $actor
$packet.ActorVersion = 14
$packet.Sequence = [uint32]::MaxValue
$packet.crouching = $packet.offHand = $true
$writer = [LiteNetLib.Utils.NetDataWriter]::new()
[Together.MyLiteNetLibExtensions]::Put[Together.ClientToServer_NetBodySyncPacket]($writer, $packet)
Assert-CoopCheck ($writer.Length -eq 48) 'pose packet size'
$writer.Put([uint32]1234567)
[Together.MyLiteNetLibExtensions]::CompressWriter($writer, 0)
$reader = [Together.MyLiteNetLibExtensions]::DecompressReader([LiteNetLib.Utils.NetDataReader]::new($writer.CopyData()))
$received = [Activator]::CreateInstance([Together.ClientToServer_NetBodySyncPacket])
[Together.MyLiteNetLibExtensions]::Get[Together.ClientToServer_NetBodySyncPacket]($reader, [ref]$received)
Assert-CoopCheck ($received.Matches($session,$actor,14) -and $received.Sequence -eq [uint32]::MaxValue -and
    $received.crouching -and $received.offHand -and $received.IncludeRagData() -and
    $reader.GetUInt() -eq 1234567 -and $reader.EndOfData) 'compressed pose round trip and payload boundary'
Assert-CoopCheck (!$received.Matches(1,$actor,14) -and !$received.Matches($session,$actor,15) -and
    !$received.Matches($session,[Together.knetid]::new(124),14)) 'reject different session, actor and entity version'
$received.is_piggyback = $true
Assert-CoopCheck (!$received.IncludeRagData()) 'no rider ragdoll payload'

$window = [Activator]::CreateInstance($assembly.GetType('Together.PoseWindow', $true))
Assert-CoopCheck (!$window.Accept(0,1,0) -and $window.Accept(1,[uint32]::MaxValue,1) -and
    $window.Accept(1,0,1.01) -and !$window.Accept(1,0,1.02) -and !$window.Accept(1,[uint32]::MaxValue,1.1)) 'zero session, wrap, duplicate and stale sequence'
Assert-CoopCheck (!$window.TryExpire(1.15) -and $window.TryExpire(1.17) -and !$window.TryExpire(2)) 'only fresh input renews the real-time timeout'
$window.IgnoreUntil(3)
$window.IgnoreUntil(2.5)
Assert-CoopCheck (!$window.Accept(1,3,2.9) -and !$window.Accept(1,2,3.1) -and $window.Accept(1,4,3.2)) 'ignore window never shortens or replays old movement'
$window.ProtectHand(4)
Assert-CoopCheck (!$window.AllowHand($false,3.3) -and $window.AllowHand($true,3.4) -and
    $window.AllowHand($false,3.5)) 'hand guard until acknowledgement'
$window.ProtectHand(5)
Assert-CoopCheck ($window.AllowHand($false,5)) 'hand guard timeout'
$window.ProtectHand(8)
Assert-CoopCheck ($window.Accept(2,1,6) -and $window.AllowHand($false,6)) 'new session starts with independent sequence and hand state'
