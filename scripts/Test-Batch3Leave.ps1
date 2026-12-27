$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$tick = Get-FeedbackMethod Compatibility/LeaveToSingleplayer.cs Tick
$scale = Get-FeedbackMethod ServerMain.cs ApplyServerTimeScale
Add-Type @"
#define FULLGAME
using System;
static class Net { public static bool IsRunning,IsHost; }
static class LobbyHostTransfer { public static bool Busy,HasRequest; }
static class SteamLobbyRecovery { public static bool Waiting; }
static class Time { public static float timeScale; }
public static class LeaveCases {
    static bool leaveAfterTransfer;
    static int count;
    static void FinishLeave(){count++; leaveAfterTransfer=false;}
    $tick
    $scale
    public static void Run(){
        leaveAfterTransfer=true;
        Net.IsRunning=Net.IsHost=false;
        LobbyHostTransfer.HasRequest=true; Tick();
        LobbyHostTransfer.Busy=true; Tick();
        LobbyHostTransfer.HasRequest=false; Tick();
        if(count!=0) throw new Exception("premature leave");
        LobbyHostTransfer.Busy=false; Tick(); Tick();
        if(count!=1) throw new Exception("fallback must leave once");
        SteamLobbyRecovery.Waiting=true; ApplyServerTimeScale(25);
        if(Time.timeScale!=0) throw new Exception("unpaused during recovery");
        SteamLobbyRecovery.Waiting=false; ApplyServerTimeScale(1);
        if(Time.timeScale!=1) throw new Exception("scale not restored");
        Console.WriteLine("PASS pending, detached, busy, fallback, recovery pause");
    }
}
"@
[LeaveCases]::Run()
