$ErrorActionPreference='Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$patch=Get-FeedbackMethod Plugin.cs DoHarmonyPatchAll
$scan=Get-FeedbackMethod Plugin.cs GetHarmonyPatchesInNamespaces
$source=Get-Content "$PSScriptRoot/../ScavPrototypeMP/Optimizinator/OptimizerMain.cs" -Raw
$install=($source -split 'FindTheBug.Install\(_harmony\);')[1].Split('_reportAt =')[0]
$call=(Get-Content "$PSScriptRoot/../ScavPrototypeMP/Plugin.cs" | Select-String '^\s+DoHarmonyPatchAll\(harmony.*;').Line
foreach($type in 'ItemTick','HeldSeat','BodyCache'){
    $text=Get-Content "$PSScriptRoot/../ScavPrototypeMP/Extras/$type.cs" -Raw
    if(!$text.Contains("namespace Together;") -or $text -notmatch "\[HarmonyPatch\]\s+internal static class $type"){throw "fixture mismatch $type"}
}
Add-Type @"
#pragma warning disable 0649,8981
using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
namespace Together {
class HarmonyPatch:Attribute{}
[HarmonyPatch] class ItemTick{}
[HarmonyPatch] class HeldSeat{}
[HarmonyPatch] class BodyCache{}
class LocalWalk{public static void Note(float a,float b){}}
static class ExtraPatches{public static void ApplyPatches(Harmony h){}}
static class log{public static void LogError(string s){}}
class Harmony {
    public Type fail;
    public Dictionary<Type,int> calls=new();
    public void PatchAll(Type t){
        calls[t]=calls.GetValueOrDefault(t)+1;
        if(t==fail)throw new InvalidOperationException();
    }
}
static class Extensions{public static Type[] GetTypesSafely(this Assembly a)=>a.GetTypes();}
public class PatchCases {
    bool stepCapEnabled;
    void RestoreMaximumDeltaTime(){}
    $patch
    $scan
    public void Run(){
        foreach(Type fail in new Type[]{null,typeof(ItemTick),typeof(BodyCache),typeof(HeldSeat)}){
            var harmony=new Harmony{fail=fail};
            var installed=new HashSet<Type>();
            $call
            var fallback=new List<Type>();
            void Try(Type t)=>fallback.Add(t);
            $install
            Console.WriteLine($"scanned={harmony.calls.Count} failed={fail} fallback={fallback.Count}");
            if(harmony.calls.Count!=3 || harmony.calls.Values.Any(n=>n!=1) ||
               (fail==null?fallback.Count!=0:fallback.Count!=1 || fallback[0]!=fail))
                throw new Exception("unexpected duplicate or missing fallback");
        }
    }
}
}
"@
[Together.PatchCases]::new().Run()
