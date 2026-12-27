$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$methods = foreach ($method in 'SyncCreate','SyncDestroy','BodyCreate','BodyDestroy','PlayerCreate','PlayerDestroy') {
    Get-FeedbackMethod Extras/ItemUpdateInator.cs $method
}
$drop = (Get-Content "$PSScriptRoot/../ScavPrototypeMP/Extras/FindTheBugInator.cs" -Raw).Split('static class FindTheBugInatorClientDrop {')[1].Split('static void Postfix')[0]
Add-Type @"
using System;
class SyncInfo {}
class SyncBody {}
class BasePlayer {}
static class Multiplayer { public static bool verbose; }
static class ItemSync { public static SyncInfo[] Client_last_inventory_state=new SyncInfo[10]; }
public static class ProbeCases {
    const bool ForceVerbose=false;
    static int calls;
    static string BodyDetail(object o){ calls++; return ""; }
    static string PlayerDetail(object o){ calls++; return ""; }
    static void SyncLife(string a,object o){calls++;}
    static void EntityLife(string a,string b,object o,string c){calls++;}
    $methods
    $drop
    public static void Run(){
        foreach(bool enabled in new[]{false,true}){
            Multiplayer.verbose=enabled;
            calls=0;
            SyncCreate(null); SyncDestroy(null); BodyCreate(null); BodyDestroy(null); PlayerCreate(null); PlayerDestroy(null);
            Prefix(out var copy);
            Console.WriteLine($"verbose={enabled} detail/lifecycle calls={calls} cloned={copy!=null}");
            if(calls!=(enabled?10:0) || enabled!=(copy!=null) || ReferenceEquals(copy,ItemSync.Client_last_inventory_state)) throw new Exception();
        }
    }
}
"@
[ProbeCases]::Run()
