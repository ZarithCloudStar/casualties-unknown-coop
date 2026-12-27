$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$guard = Get-FeedbackMethod SyncSystems/ItemSynchronizer.cs ShouldRunSafeUnload
Add-Type @"
using System;
static class Net { public static bool IsRunning; }
class ItemsContainerInfo { public bool has_container; public object item; }
public class UnloadCases {
    $guard
    public static void Run(){
        var info=new ItemsContainerInfo{has_container=true,item=new object()};
        if(ShouldRunSafeUnload(info)) throw new Exception("offline");
        Net.IsRunning=true;
        if(!ShouldRunSafeUnload(info) || ShouldRunSafeUnload(null)) throw new Exception("container");
        info.has_container=false;
        if(ShouldRunSafeUnload(info)) throw new Exception("loose");
        info.has_container=true; info.item=null;
        if(ShouldRunSafeUnload(info)) throw new Exception("missing");
        Console.WriteLine("PASS network unload predicate");
    }
}
"@
[UnloadCases]::Run()
