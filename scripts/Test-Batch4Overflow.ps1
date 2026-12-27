$ErrorActionPreference='Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$methods=foreach($m in 'EndGearCapture','Reclaim','Seat','TrySlot','FreeSlots'){
    Get-FeedbackMethod Extras/PlayerCheckpoint.cs $m
}
$file='Compatibility/PlayerPlacementCheckpoint.cs'
$pose=Get-FeedbackMethod $file TryApply
if(Select-String "$PSScriptRoot/../ScavPrototypeMP/$file" -Pattern 'bool TryGetPose'){$pose+=(Get-FeedbackMethod $file TryGetPose)}
$foreign=Get-FeedbackMethod Extras/GearOwner.cs IsForeign
Add-Type @"
#define FULLGAME
#pragma warning disable 0649,0414,8981
using System;
using System.Collections.Generic;
record struct Vector2(float x,float y){public static Vector2 zero=>default;}
record struct Vector3(float x,float y,float z=0){
    public static implicit operator Vector3(Vector2 p)=>new(p.x,p.y);
}
class Transform {public Vector3 position; public Transform parent; public void SetParent(Transform t)=>parent=t;}
class InventorySlot {public Transform transform=new(); public bool isHand=true,dropWhenUnconscious,canPickUp; public object limb;}
class Body {
    public Transform transform=new(); public string name; public bool isRight;
    public InventorySlot[] slots={new(),new(),new(){isHand=false}};
    public bool HoldingItem(int index)=>index<2;
    public void PickUpItem(Item i,int n,bool force)=>throw new Exception("illegal slot");
    public void ForceSwitchDir(bool r){}
    public void SetVelocity(Vector2 v){}
}
class Stats {public bool wearable,onlyHoldInHands=true;}
class Item {public Transform transform=new(); public Stats Stats=new();public string id="torch";public Item gameObject=>this;}
class ScavPlayer {
    public Body body=new();
    public string GetPersistentId()=>"key";
    public void ResetEntropy(){}
    public void Server_TeleportCharacter(Vector2 pos)=>body.transform.position=pos;
}
class WorldGeneration {public int biomeDepth=7; public static WorldGeneration world=new();}
static class WorldSnapshotTransfer {public static string Token="abc";}
static class Net {public static object ServerEntityManager=new();public static bool IsServer=true;}
static class DeferredPlayerSaveRestore {public static bool InProgress=true;}
static class log {public static bool verbose=false;public static void warn(string s){}public static void l(string s){}public static void error(string s)=>throw new Exception(s);}
static class GearOwner {$foreign}
static class HeldSeat {public static void Release(Item i){}public static void Seat(Body b,Item i,int n)=>throw new Exception();}
class NetObjectRegistry {
    public static Vector3 published;
    public static int writes;
    Item item;
    public static NetObjectRegistry Server_EnsureItemIsNetworkRegistered(Item i)=>new(){item=i};
    public void WriteObjectIntoPacket(){published=item.transform.position;writes++;}
}
static class PlayerPlacementCheckpoint {
    internal sealed class Pose {public float x=150,y=-80;public bool right; public int layer=7;}
    static Dictionary<string,Pose> saved=new(){{"key",new()}};
    static object session=Net.ServerEntityManager;
    static WorldGeneration world=WorldGeneration.world;
    static string generation=WorldSnapshotTransfer.Token;
    static Dictionary<ScavPlayer,Body> applied=new();
    $pose
}
public static class OverflowCases {
    static List<Item> _born=new();
    static Dictionary<string,List<Item>> _gear=new();
    static bool _capture;
    static string PersistentKey(ScavPlayer p)=>p.GetPersistentId();
    static Body OwnerBody(Item i)=>null;
    static string OwnerKey(Body b)=>null;
    static bool Seated(Item i,Body b)=>false;
    static bool TryWear(Body b,Item i)=>false;
    static bool TryBag(Body b,Item i)=>false;
    static int retired;
    static void RetireInventoryItem(Item i)=>retired++;
    $($methods -join "`n")
    public static void Run(){
        foreach(var token in new[]{"abc","stale"}){
            var p=new ScavPlayer();p.body.transform.position=new(1,2); WorldSnapshotTransfer.Token=token;
            var item=new Item();_born.Add(item);NetObjectRegistry.writes=0;
            EndGearCapture(p,true);
            bool applied=PlayerPlacementCheckpoint.TryApply(p);
            var pos=NetObjectRegistry.published;
            Console.WriteLine($"token={token} applied={applied} gear={pos} body={p.body.transform.position}");
            if(applied!=(token=="abc") || pos!=p.body.transform.position || NetObjectRegistry.writes!=1 || _gear["key"].Count!=0)
                throw new Exception("overflow published away from destination or retained");
            item.transform.position=new(20,30);
            Reclaim(p.body,_gear["key"],"key");
            if(item.transform.position!=new Vector3(20,30))throw new Exception("reclaimed published item");
            _born.Add(new());EndGearCapture(p,false);
            if(NetObjectRegistry.writes!=1)throw new Exception("failed capture published");
        }
        if(retired!=2)throw new Exception("failed capture not retired");
        Console.WriteLine("PASS occupied hands, no usable bag, pending pose, stale generation and failed capture");
    }
}
"@
[OverflowCases]::Run()
