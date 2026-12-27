$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$copy = Get-FeedbackMethod Net/Net.cs CopyForHost
Add-Type @"
#define FULLGAME
using System;
using System.Collections.Generic;
public class NetPublicServerInfo {
    string name="before";
    string[] modlist={"a"};
    List<ulong> steamfriends=new(){1};
    Dictionary<string,string> modDetails=new(StringComparer.OrdinalIgnoreCase){{"A","one"}};
    $copy
    public static void Run(){
        var original=new NetPublicServerInfo();
        var copy=original.CopyForHost();
        if(copy.modDetails["a"]!="one" || copy.name!="before") throw new Exception("copy");
        copy.name="after"; copy.modlist[0]="b"; copy.steamfriends.Clear(); copy.modDetails.Clear();
        if(original.name!="before" || original.modlist[0]!="a" || original.steamfriends.Count!=1 || original.modDetails.Count!=1)
            throw new Exception("aliased host metadata");
        Console.WriteLine("PASS independent host settings and collections");
    }
}
"@
[NetPublicServerInfo]::Run()
