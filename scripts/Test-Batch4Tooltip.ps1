$ErrorActionPreference='Stop'
$src=Get-Content "$PSScriptRoot/../ScavPrototypeMP/Optimizinator/Fixes/FixItemTooltip.cs" -Raw
$body=$src.Substring($src.IndexOf('internal static class FixItemTooltip')).Replace('static bool Prefix','internal static bool Prefix').Replace('static void Postfix','internal static void Postfix')
Add-Type @"
#define FULLGAME
#pragma warning disable 0649,8981
using System;
using System.Collections.Generic;
namespace Together {static class log {public static bool verbose;}}
static class Locale { public static string currentLangName="EN"; }
class Stats {
    public string fullName="mag";
    public Stats rec=>this;
    public bool recognizable=true;
    public float rotSpeed;
    public int GetValue(Item i)=>5;
}
class Item {
    public bool favourited,isWet,hasBattery;
    public int preset;
    public string label,batteryType;
    public float condition,totalWeight;
    public Stats Stats=new();
    public Item battery;
    public AmmoScript ammo=new();
    public bool TryGetComponent<T>(out T c) where T:class {c=ammo as T;return c!=null;}
    public TimeSpan TimeUntilDecayed()=>default;
    public int GetInstanceID()=>7;
}
class AmmoScript {public int itemType=1,maxRounds=8,rounds=3;}
class Container {public float maxWeight;public float GetHoldingWeight()=>0;}
class BoughtItem {public float time;}
class WaterContainerItem {public float CurrentTotal,Capacity,amount;public string liquidId;public List<WaterContainerItem> stack;}
static class PlayerCamera {public static bool alwaysExpandDescriptions;}
static class Input {public static bool GetKey(string k)=>false;}
static class KeyBinds {public static string GetBind(string k)=>k;}
static class Mathf {public static int RoundToInt(float f)=>(int)Math.Round(f);public static int FloorToInt(float f)=>(int)Math.Floor(f);}
$body
public class TooltipCases {
    public static void Run(){
        var item=new Item();
        void Expect(bool miss){
            (string,string) text=default;
            int stamp=0;
            if(FixItemTooltip.Prefix(item,ref text,ref stamp)!=miss)throw new Exception("tooltip stale: "+Locale.currentLangName+" "+item.ammo.maxRounds);
            if(miss)FixItemTooltip.Postfix(item,("mag",Locale.currentLangName),stamp);
        }
        Expect(true);Expect(false);
        Locale.currentLangName="zh-CN";Expect(true);Expect(false);
        item.ammo.maxRounds=10;Expect(true);
        item.ammo.itemType=2;Expect(true);
        item=new Item();Expect(true);Expect(false);
        Console.WriteLine("PASS tooltip hits, locale switch, magazine capacity/type, instance replacement");
    }
}
"@
[TooltipCases]::Run()
