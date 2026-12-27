$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$method = Get-FeedbackMethod Extras/PlayerCheckpoint.cs CaptureLayerState
foreach($path in 'Extras/PlayerCheckpoint.cs','Patches/SavesystemPatch.cs'){
    if((Get-Content "$PSScriptRoot/../ScavPrototypeMP/$path" -Raw) -notmatch 'CaptureLayerState\(dict, midlevel\)') {throw $path}
}
Add-Type @"
#define FULLGAME
using System;
using System.Collections.Generic;
static class TpDoors {public const string SaveKey="TPDOORS"; public static int Capture()=>42;}
static class EndingFlow {public static bool Active; public static int Capture()=>7;}
public class HeaderCases {
    $method
    public static void Run(){
        foreach(bool mid in new[]{true,false})
        foreach(bool active in new[]{true,false}){
            EndingFlow.Active=active;
            var d=new Dictionary<string,object>{{"SAVEID",9}};
            CaptureLayerState(d,mid);
            if(d.ContainsKey("TPDOORS")!=mid || d.ContainsKey("ENDING")!=active || (int)d["SAVEID"]!=9) throw new Exception();
        }
        Console.WriteLine("PASS both writers, mid/next layer and ending combinations");
    }
}
"@
[HeaderCases]::Run()
