$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$file=Get-Content "$PSScriptRoot/../ScavPrototypeMP/Fullgame/FullgamePatches.cs" -Raw
$method=$file.Substring($file.IndexOf('class TrackerGuardSpawner')).Split('[HarmonyPrefix]')[0]
$method=$method.Substring($method.IndexOf('void Update()')).TrimEnd().TrimEnd('}').TrimEnd()
Add-Type @"
using System;
static class Net { public static bool IsRunning,IsClient; }
static class EndingFlow { public static bool Active,SettlementLocked; }
class EndLabScript {
    public static EndLabScript instance=new();
    public bool doingEscape=true;
    public static explicit operator bool(EndLabScript e)=>true;
}
class GuardSpawner {
    public GuardSpawner transform=>this;
    public int position=>0;
    public float openProgress=0,minDistanceToSpawn=0,maxDistanceToSpawn=10,minTimeBetweenSpawn=0;
    public int guardsToSpawn=1,spawned=0;
    public void CreateGuard()=>spawned++;
}
static class Time {public const float deltaTime=1;}
static class Mathf {public static float Sqrt(float f)=>f;}
static class NetBody { public static (int,float) GetNearestBody(int p,bool b)=>(0,1); }
public class SpawnCases {
    GuardSpawner og=new();
    $method
    public static void Run(){
        var tracker=new SpawnCases();
        Net.IsRunning=false;tracker.Update();
        Net.IsRunning=EndingFlow.Active=EndingFlow.SettlementLocked=true;tracker.Update();
        if(tracker.og.openProgress!=0 || tracker.og.spawned!=0) throw new Exception("locked");
        EndingFlow.SettlementLocked=false;
        Net.IsClient=true;tracker.Update();
        Net.IsClient=false;tracker.Update();
        if(tracker.og.spawned!=1) throw new Exception("authority");
        Console.WriteLine("PASS offline tracker, settlement lock, client and server");
    }
}
"@
[SpawnCases]::Run()
