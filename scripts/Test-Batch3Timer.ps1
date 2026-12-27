$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$late=Get-FeedbackMethod ServerMain.cs LateUpdate
$server=Get-Content "$PSScriptRoot/../ScavPrototypeMP/ServerMain.cs" -Raw
if($server -notmatch '!Net.IsDedicatedServer && !DedicatedServer.Active && !Util.IsInWorld\(\) && Multiplayer.rules.AutoContinue') {throw 'host timer overlaps dedicated'}
Add-Type @"
using System;
static class Net {public static bool IsRunning=true,IsDedicatedServer;}
public class TimerCases {
    int sleep,timer;
    void HandleSleepUpdate()=>sleep++;
    void HandleDedicatedServerUpdate()=>timer++;
    $late
    public static void Run(){
        var c=new TimerCases();
        c.LateUpdate();
        if(c.timer!=0) throw new Exception("host double count");
        Net.IsDedicatedServer=true; c.LateUpdate();
        Net.IsRunning=false; c.LateUpdate();
        if(c.timer!=1 || c.sleep!=2) throw new Exception("dedicated or sleep tick");
        Console.WriteLine("PASS host/dedicated timer separation");
    }
}
"@
[TimerCases]::Run()
