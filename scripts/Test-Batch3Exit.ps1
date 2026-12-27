$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$exitMethod=Get-FeedbackMethod Compatibility/SessionLog.cs CleanExit
Add-Type @"
using System;
using System.Collections.Generic;
class Work {public string Text;}
class Thread {
    public static Thread CurrentThread=new();
    public int joins;
    public void Join(int ms)=>joins++;
    public void Set(){}
}
public static class ExitCases {
    static bool cleanExitRequested,accepting=true,stopping;
    static object gate=new();
    static Thread worker=new(),wake=new();
    static Queue<Work> pending=new();
    static string Stamp()=>"stamp";
    static int deletes;
    static void DeleteLiveReports()=>deletes++;
    $exitMethod
    public static void Run(){
        CleanExit(); CleanExit();
        if(!stopping || accepting || worker.joins!=1 || deletes!=1 || pending.Count!=1) throw new Exception("duplicate cleanup");
        Console.WriteLine("PASS two exit events, one final log, join and cleanup");
    }
}
"@
[ExitCases]::Run()
