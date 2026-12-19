# Run production session methods with deterministic stand-ins for Unity, LES and transport.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
$src = Join-Path $PSScriptRoot ../ScavPrototypeMP
function Get-TestMembers($file, $type, $names) {
    $syntax = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText("$src/$file"))
    $class = $syntax.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] -and $_.Identifier.Text -eq $type
    }
    ($class.Members | Where-Object { $_.Identifier.Text -in $names } | ForEach-Object ToString) -join "`n"
}
$manager = Get-TestMembers Patches/MinigamePatches.cs MinigameMPManager @(
    'MinigameSession','FixedUpdate','CleanUnusedSessions','Server_ForgetPlayer','Server_PlayerExitedMinigame',
    'Server_EndMinigame','Server_ForceEndMinigameForPlayer','GetSessionThisPlayerIsInvolvedIn','Server_GetSessionForObject'
)
$player = Get-TestMembers Player.cs ScavPlayer @(
    'HasMinigameState','IsInMinigame','minigame_current_type','minigame_session','minigame_targetobject'
)
$code = Get-Content "$PSScriptRoot/MinigameSessionTests/Program.cs" -Raw
$code = $code.Replace('/*manager*/',$manager).Replace('/*player*/',$player)
Add-Type -TypeDefinition $code -CompilerOptions '/define:RELEASE'
[SessionTest]::Run()

# Transport callbacks cannot run outside the game. Check wiring separately from the behavioral tests.
function Assert-DisconnectPath($file, $pattern, $description) {
    if ((Get-Content "$src/$file" -Raw) -notmatch $pattern) { throw $description }
    "PASS wiring $description"
}
Assert-DisconnectPath Net/SteamworksNet.cs '(?s)ClosedByPeer.*?RemoveSteamUser\(remote\)' 'Steam disconnect'
Assert-DisconnectPath Net/SteamworksNet.cs '(?s)void Kick\(knetid clientid.*?RemoveSteamUser\(steamid\)' 'Steam kick'
Assert-DisconnectPath Net/Net.cs '(?s)OnPeerDisconnected\(.*?Net.RemoveServerPlayer\(klpe.netPlayer\)' 'direct disconnect'
Assert-DisconnectPath Net/Net.cs '(?s)NetTransportBase.Kick\(.*?peer.Disconnect\(writer\)' 'direct kick'
Assert-DisconnectPath Net/Net.cs '(?s)PlayerSessionState.Forget\(player.Id\).*?manager.RemovePlayer\(player\)' 'cleanup before id reuse'
Assert-DisconnectPath Extras/PlayerSessionState.cs 'MinigameMPManager.Server_ForgetPlayer\(id\)' 'session cleanup hook'
