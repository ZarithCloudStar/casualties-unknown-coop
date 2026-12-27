$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$guard = Get-FeedbackMethod Content/NetBody.cs CurrentSpectator
$map = Get-Content "$PSScriptRoot/../ScavPrototypeMP/ScavMultiplayer.cs" -Raw
if($map -notmatch 'ScavPlayer.LocalPlayer != null && PlayerCamera.main\?\.body != null\) \{\s*ScavPlayer.BodyToPlayerDict') {throw 'unguarded map'}
Add-Type @"
using System;
class Body {}
class WorldGeneration { public static WorldGeneration world=new(); }
static class Util { public static bool active=true; public static bool IsInWorld()=>active; }
static class Net { public static bool IsRunning=true, IsServer=true; public static object ServerEntityManager=new(); }
class ScavPlayer {
    public static ScavPlayer current=new();
    public Body body=new();
    public int playerId=1;
    public static bool TryGetPlayerFromClientId(int id,out ScavPlayer p){p=current;return true;}
}
public class SpectatorCases {
    $guard
    public static void Run(){
        var p=ScavPlayer.current;var b=p.body;var w=WorldGeneration.world;var s=Net.ServerEntityManager;
        bool Valid()=>CurrentSpectator(p,b,s,w);
        if(!Valid() || CurrentSpectator(p,b,new object(),w) || CurrentSpectator(p,b,s,new WorldGeneration()) ||
           CurrentSpectator(p,new Body(),s,w)) throw new Exception("stale session or body");
        Util.active=false;
        if(Valid()) throw new Exception("left world");
        Util.active=true; ScavPlayer.current=new ScavPlayer();
        if(Valid()) throw new Exception("recycled id");
        Console.WriteLine("PASS current player, world exit, session/body/ID replacement");
    }
}
"@
[SpectatorCases]::Run()
