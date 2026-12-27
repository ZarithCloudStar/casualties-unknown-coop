# Compile production combat guards and trader capture/restore against a memory scene.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$source = "$PSScriptRoot/../ScavPrototypeMP"
$combat = Get-Content "$source/SyncSystems/CombatStuff.cs" -Raw
$fire = Get-FeedbackMethod SyncSystems/CombatStuff.cs _GunFirePostfix_CheckForHitsAndTellServer
$solo = $fire.Substring(0,$fire.IndexOf('var npc = body.GetNetBody();')) + '}'
if ($fire -notmatch '(?s)finally\s*\{[^}]*LastActiveShooterIsSuicide = false;[^}]*LastActiveShooter = null;[^}]*LastActiveShooterGun = null;') {throw 'Shooter state must clear on exceptions'}
$hit = Get-FeedbackMethod SyncSystems/CombatStuff.cs Shoot_DidHitABody
$attack = Get-FeedbackMethod Content/NetBody.cs CanAttackThisGuy
$trade = 'CaptureItems','CaptureState','ApplySavedState','FlagsOf','MarkNativeStarted','HasInitializedInventory','AfterNativeStart','ApplyMovement','Eligible','Resource','Finite' |
    ForEach-Object {Get-FeedbackMethod Compatibility/TraderLoadRecovery.cs $_}
$data=Get-Content "$source/Compatibility/WorldObjectSnapshotData.cs" -Raw
$records=$data.Substring($data.IndexOf('internal sealed class WorldTraderPlacement'),$data.IndexOf('internal sealed class WorldBackgroundRecord')-$data.IndexOf('internal sealed class WorldTraderPlacement')) -replace '(?m)^.*\[JsonProperty.*$',''
$flags=Get-Content "$source/Compatibility/TraderLoadRecovery.cs" -Raw
$flags=$flags.Substring($flags.IndexOf('sealed class RuntimeFlags'),$flags.IndexOf('static int generation')-$flags.IndexOf('sealed class RuntimeFlags'))
Add-Type -TypeDefinition @"
#pragma warning disable 0649, 0169, 8981
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
$records
class Net { public static bool IsRunning, IsServer=true; }
class Util { public static bool GameIsFull()=>true; }
class Multiplayer { public static Multiplayer rules = new(); public bool PVP=true, Teams; }
class PlayerCamera { public static PlayerCamera main; public Body body; }
class Player {public int levelPlayTime=5,playerColor;}
class Body {
    public bool alive=true,isRight=true;
    public NetBody owner;
    public Transform transform=new();
    public Limb[] limbs;
    public Body(){ limbs=new[]{new Limb{body=this}}; }
    public Limb GetClosestLimb(int point)=>limbs[0];
    public T GetComponent<T>() where T:class => owner as T;
    public bool TryGetNetBody(out NetBody nb){nb=owner;return nb!=null;}
    public bool IsBodyLocal()=>true;
}
class Limb {
    public Body body;
    public bool TryGetNetBody(out NetBody nb)=>body.TryGetNetBody(out nb);
}
class NetBody {
    public Body body;
    public NetBody carrying_person,piggybacking_on;
    public Player plr=new();
    public bool IsPlayer=true;
    public int GetHeadPos()=>0;
    public void OnDamageEvent(BodyDamageEvent e){}
    $attack
}
class BodyDamageEvent { public BodyDamageEvent(int b,NetBody nb,int i){} }
class Collider {
    public Body body;
    public T GetComponent<T>() where T:class => body as T;
}
class RaycastHit2D {public Collider collider=new();public int point;}
struct Vector2 {
    public float x,y;
    public Vector2(float x,float y){this.x=x;this.y=y;}
    public static Vector2 operator +(Vector2 a,Vector2 b)=>a;
    public static Vector2 operator *(Vector2 a,float b)=>a;
}
class Transform {
    public (float x,float y,float z) position;
    public Vector2 right;
    public bool TryGetComponent<T>(out T value){value=default;return false;}
}
class TrackerGunScript {
    public Body body;
    public bool replayingShot;
    public int shotsPerFire=1;
    public void ScanForBody(){}
}
class GunScript {
    public TrackerGunScript tracker=new();
    public Transform barrel=new(),transform=new();
    public int shotsPerFire,structureDamage,animalDamage;
    public T GetOrAddComponent<T>() where T:class=>tracker as T;
}
class FireInfo {
    public (float x,float y,float z) pos;
    public Vector2 dir;
    public bool doTinnitus,ignoreBody,forceHead;
    public int structureDamage,animalDamage;
    public Transform ignoreTrans;
}
class TurretScript {public int build; public static FireInfo info; public static void Shoot(FireInfo f)=>info=f;}
class TrapClaim { public static void NoteTurret(Body body,Limb limb){} }
class Color { public static int green; }
class DebugHelp { public static bool _DEV_VISUALISE_NET_EVENTS; public static void OnNetEvent(int p,string msg,int color){} }
class BuildingEntity {public float hp=450; public bool cantHit=true; public float GetHealth()=>hp; public void SetHealth(float h,bool b)=>hp=h;}
class TraderMoodState {public bool threatApplied;}
class LookTarget {public bool scaredFace;}
class TraderLoadWatch {public int token;public WorldTraderPlacement pendingPlacement;}
class TraderItem {public int value;public string id;public bool bought;public TraderScript.TraderItemPreference preference;}
class TraderScript: WorldFields {
    public enum TraderItemPreference { Indifferent, High, Low }
    public List<TraderItem> items=new();
    public BuildingEntity building=new();
    public TraderLoadWatch watch=new();
    public Transform head=null,transform=new();
    public TraderScript gameObject=>this;
    public bool activeInHierarchy,enabled=true;
    public TraderScript eyes=>this;
    public int[] eyeSprites={0,1,2};
    public int sprite;
    public bool hostile=>hostility>0;
    public T GetComponent<T>() where T:class=> (building as T) ?? (watch as T);
    public bool TryGetComponent<T>(out T b) where T:class {b=GetComponent<T>();return b!=null;}
    public T GetOrAddComponent<T>() where T:new()=>new();
}
class WorldFields {
    public Vector2 desiredPos;
    public RangeF MoveRange;
    public int character,freeAmount,hostileLineTime,valueGiven,totalValueGiven;
    public float sitTime,reputation,hostility,haggleAmount;
    public bool freeDressing,didHug,startedConvo,farEnoughToMove,didMove;
}
record struct RangeF(float min,float max);
class Mathf {public static int Clamp(int v,int a,int b)=>Math.Clamp(v,a,b); public static int Max(int a,int b)=>Math.Max(a,b);}
class Item {public static object GetItem(string id)=>id;}
class Time {public static float time;}
class log {public static void warn(string s){} public static void l(string s){} public static void error(string s)=>throw new Exception(s);}
class TraderCommit {public static void Publish(TraderScript t){}}
class NetObjectRegistry {public static NetObjectRegistry Server_EnsureItemIsNetworkRegistered(object o)=>null;public void WriteObjectIntoPacket(){}}
public class PartnerRegression {
    static NetBody LastActiveShooter;
    static TrackerGunScript LastActiveShooterGun;
    static bool LastActiveShooterIsSuicide,SuppressBodyDamage,HitOnlyStatic;
    static FireInfo last_fire_info=new();
    static List<Limb> JustHitLimbs=new();
    static Vector2 RollVerticalSpread(GunScript g)=>new();
    $solo
    $($hit.Replace('public static','static'))
    $flags
    static object observedWorld,observedSession;
    static bool Current(object w, object s,int token)=>token==1;
    $($trade -join [Environment]::NewLine)
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    public static void Run(){
        var b=new Body();b.owner=new NetBody{body=b};b.transform.position=(3,4,5);
        var g=new GunScript();g.tracker.body=b;g.barrel.position=(9,8,7);
        var hit=new RaycastHit2D();hit.collider.body=b;
        _GunFirePostfix_CheckForHitsAndTellServer(g,false);
        Check(TurretScript.info.ignoreBody&&!TurretScript.info.forceHead&&TurretScript.info.pos==g.barrel.position,"solo barrel and self exclusion");
        _GunFirePostfix_CheckForHitsAndTellServer(g,true);
        Check(!TurretScript.info.ignoreBody&&TurretScript.info.forceHead&&TurretScript.info.pos==b.transform.position,"solo suicide");
        _GunFirePostfix_CheckForHitsAndTellServer(null,false);
        Net.IsRunning=true;
        Check(!Shoot_DidHitABody(hit),"turret still damages local body");
        LastActiveShooterGun=g.tracker;
        Check(Shoot_DidHitABody(hit),"gun without network shooter cannot become turret");
        LastActiveShooter=b.owner;
        b.alive=false;
        Check(!b.owner.CanAttackThisGuy(b)&&!b.owner.CanAttackThisGuy(null)&&Shoot_DidHitABody(hit),"self before PVP and death");
        LastActiveShooterIsSuicide=true;
        Check(!Shoot_DidHitABody(hit),"multiplayer suicide");
        hit.collider=null;
        Check(Shoot_DidHitABody(hit),"missing collider after destruction");

        var t=new TraderScript{reputation=87,hostility=2,haggleAmount=0,freeDressing=true,freeAmount=3,didHug=true,startedConvo=true,totalValueGiven=77,valueGiven=16};
        t.items.Add(new TraderItem{id="torch",value=28,bought=true,preference=TraderScript.TraderItemPreference.High});
        ApplySavedState(t,new WorldTraderPlacement());
        Check(t.items.Count==1,"legacy placement keeps generated inventory");
        for(int i=0;i<2;i++){
            var p=new WorldTraderPlacement{items=CaptureItems(t),state=CaptureState(t),desired=new float[]{1,2}};
            t=new TraderScript();t.building.hp=600;
            ApplySavedState(t,p);
            Check(HasInitializedInventory(t)&&t.items.Single().id=="torch"&&t.items[0].bought&&t.items[0].value==28,"saved stock survives repeat load");
            t.watch.token=1;t.watch.pendingPlacement=p;
            t.items.Clear();t.items.Add(new TraderItem{id="reroll"});t.reputation=0;
            AfterNativeStart(t);
            Check(t.items.Single().id=="torch"&&t.reputation==87&&t.hostility==2&&t.sprite==2&&t.haggleAmount==0&&t.freeAmount==3&&t.freeDressing&&t.didHug&&t.startedConvo&&t.valueGiven==16&&t.totalValueGiven==77&&t.building.hp==450,"deferred Start restores original stock, trade and visuals");
        }
        ApplySavedState(t,new WorldTraderPlacement{items=new()});
        Check(HasInitializedInventory(t)&&CaptureItems(t).Count==0,"bought-out inventory remains empty");
        t.building.hp=0;
        Check(!Eligible(t,out var reason)&&reason=="dead","dead merchant excluded from capture");
    }
}
"@
[PartnerRegression]::Run()
