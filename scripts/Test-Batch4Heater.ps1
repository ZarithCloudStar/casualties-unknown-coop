$ErrorActionPreference='Stop'
$src=Get-Content "$PSScriptRoot/../ScavPrototypeMP/SyncSystems/BuildingSynchronizer.cs" -Raw
$heater=$src.Substring($src.IndexOf('public class HeaterMultiplayerRewrite')).Split('// this can be used on dead players')[0]
$src=Get-Content "$PSScriptRoot/../ScavPrototypeMP/Fullgame/Phase45Compat.cs" -Raw
$render=$src.Substring($src.IndexOf('static class Heater_OnWillRenderObject_AllBodies_MultiplayerPatch')).Split('// coldPuff:')[0].Replace('static bool Prefix','internal static bool Prefix')
Add-Type @"
#define FULLGAME
#pragma warning disable 0649
using System;
class Body { public float temperature=30; public bool blocked; }
class NetBody {
    public Body body=new();
    public static NetBody[] list={new(),new(){body=new Body{blocked=true}}};
    public static NetBody[] GetBodiesInRadius(Vector2 v,float d)=>list;
}
static class Net {public static bool IsRunning=true,IsServer=true;}
static class Time {public static float time=1;}
static class Mathf {public static float Lerp(float from,float to,float k)=>from+(to-from)*k;}
static class JoinSpawnProtection { public static bool BlocksDamage(Body b)=>b.blocked; }
static class MedicalSync { public static void Server_QueueSendCharacterHealth(NetBody b,bool flag){} }
struct Vector2 {}
class Heater {
    public bool enabled=true,isHeater=true;
    public float desiredTemp=40, tempLerpStrength=0.5f, lastTime, maxDistance=10;
    public Vector2 position;
    public Heater transform=>this;
}
class Traverse {
    Heater h;
    public static Traverse Create(Heater h)=>new(){h=h};
    public Traverse Field(string s)=>this;
    public T GetValue<T>()=>(T)(object)h.lastTime;
    public void SetValue(float f)=>h.lastTime=f;
}
public class MonoBehaviour {
    internal Heater current=new();
    protected T GetComponent<T>()=>(T)(object)current;
}
$render
$($heater.Replace('void Update()', 'public void Update()'))
public static class HeaterCases {
    public static void Run(){
        foreach(bool server in new[]{true,false})foreach(bool updateFirst in new[]{true,false}){
            Net.IsServer=server;
            var h=new HeaterMultiplayerRewrite();
            foreach(var nb in NetBody.list)nb.body.temperature=30;
            if(updateFirst)h.Update();
            Heater_OnWillRenderObject_AllBodies_MultiplayerPatch.Prefix(h.current);
            h.Update();
            Console.WriteLine($"server={server} updateFirst={updateFirst} normal={NetBody.list[0].body.temperature} protected={NetBody.list[1].body.temperature}");
            if(NetBody.list[0].body.temperature!=(server?35:30) || NetBody.list[1].body.temperature!=30)
                throw new Exception("heater order / spawn protection");
        }
    }
}
"@
[HeaterCases]::Run()
