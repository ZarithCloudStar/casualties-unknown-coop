$ErrorActionPreference='Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$file='Extras/MoveCommit.cs'
$src=Get-Content "$PSScriptRoot/../ScavPrototypeMP/$file" -Raw
function Get-MoveSection($a,$b) {
    $start=$src.IndexOf($a)
    $src.Substring($start,$src.IndexOf($b,$start)-$start)
}
$methods=foreach($name in 'ResolveRowTarget','Apply','Fresh','Release','DropOlder','BookFor','Store','Tick'){
    Get-FeedbackMethod $file $name
}
Add-Type @"
#pragma warning disable 0649,0414,0169,8981
using System;
using System.Collections.Generic;
using System.Linq;
using knetid=System.UInt16;
namespace UnityEngine { static class Random { public static int Range(int a,int b)=>1; } }
class Transform {
    public Transform parent;
    public Vector3 localPosition,localScale;
    public Quaternion localRotation;
    public bool IsChildOf(Transform t)=>this==t || (parent!=null && parent.IsChildOf(t));
}
record struct Vector3(int x);
struct Quaternion {}
struct Vector2 {}
enum RigidbodyType2D { Dynamic }
class RB { public Vector2 velocity; public float angularVelocity; public bool simulated=true; public RigidbodyType2D bodyType; }
class Stats { public int wearSlotId; public bool wearable=true; public string desiredWearLimb; }
class Item {
    public ushort id;
    public Transform transform=new();
    public Stats Stats=new();
    public float totalWeight=1;
    public RB rb=new();
}
class Container {
    public Transform transform=new();
    public float GetHoldingWeight()=>0;
    public float maxWeight=10;
}
class Limb { public bool dismembered; public Transform transform=new(); }
class Body {
    public bool conscious=true;
    public Limb[] slots={new(),new()};
    public Limb limb=new();
    public Limb LimbByName(string name)=>limb;
    public Item GetItem(int slot)=>ItemSync.items.Values.SingleOrDefault(i=>i.transform.parent==slots[slot].transform);
    public Item GetWearableBySlotID(int id)=>ItemSync.items.Values.SingleOrDefault(i=>i.transform.parent==limb.transform);
    public void DropItem(int slot)=>ItemSync.SafeUnloadItem(GetItem(slot));
}
class NetBody { public Body body=new(); }
class SyncInfo {
    public ushort syncId;
    public byte Version=1;
    public Item go;
    public void WriteContainerInfo(){
        if(ItemSync.SuppressContainerWrite!=0)throw new Exception("published early");
        ItemSync.published[syncId]=go.transform.parent;
    }
    public void WriteObjectIntoPacket()=>WriteContainerInfo();
    public void RetireClientItemReplica()=>throw new Exception();
}
static class ItemSync {
    public const byte OfflineStored=5;
    public static int SuppressContainerWrite, fault;
    public static Action afterLoad;
    public static Dictionary<ushort,Item> items=new();
    public static Dictionary<ushort,Transform> published=new();
    public static bool TryGetItemSyncInfo(ushort id,out SyncInfo si){
        si=new SyncInfo{syncId=id,go=items[id]};return true;
    }
    public static bool TryGetSyncInfo(Item i,out SyncInfo si)=>TryGetItemSyncInfo(i.id,out si);
    public static bool CheckIfBodyCanStealThisItem(Item i,Body b)=>true;
    public static bool CheckIfBodyReachThisItem(Item i,Body b)=>true;
    public static bool HostCanSeat(Body b,Item i,int slot,out string why){why=null;return true;}
    public static MoveReason LoadWouldTake(Container c,Item i)=>MoveReason.Ok;
    public static void SafeUnloadItem(Item i){i.transform.parent=null;i.rb.simulated=true;}
    public static void DetachToWorld(Item i)=>SafeUnloadItem(i);
    static void Seat(Item i,Transform t){i.transform.parent=t;i.transform.localPosition=new(0);i.rb.simulated=false;}
    public static void MoveToSlot(Body b,Item i,int slot)=>Seat(i,b.slots[slot].transform);
    public static bool Body_ForceWearWearable(Body b,Item i){
        var old=b.GetWearableBySlotID(0);
        if(old!=null)SafeUnloadItem(old);
        Seat(i,b.limb.transform);return true;
    }
    public static void Container_ForceLoadItem(Item i,Container c)=>Seat(i,c.transform);
    public static MoveReason Container_ForceLoadItemForMove(Item i,Container c){
        if(SuppressContainerWrite==0)throw new Exception("missing suppression");
        if(fault==1)return MoveReason.ContainerLimits;
        if(fault==2){Seat(i,c.transform);throw new InvalidOperationException("injected");}
        if(fault!=3)Seat(i,c.transform);
        afterLoad?.Invoke();
        return MoveReason.Ok;
    }
}
static class BagSleep { public static void Wake(Item i){} }
static class HeldSeat { public static void Release(Item i){} }
static class log {public static bool verbose=false; public static void warn(string s){Console.WriteLine(s.Split('\n')[0]);}}
static class Plugin { public static Logger log=new(); }
class Logger { public void LogInfo(string msg){} }
static class NetObjectRegistry {public static bool TryGetSyncInfo(ushort id,out SyncInfo si)=>ItemSync.TryGetItemSyncInfo(id,out si);}
static class Time {public static float realtimeSinceStartup;}
static class Net {public static bool IsRunning=true,IsServer=false;}
static class Util {public static void DoAlert(string msg){}}
static class PlayerCamera {public static object main=null;}
$(Get-MoveSection 'public enum MoveKind' '    internal static bool Held')
$(Get-MoveSection '    static Receipt Commit' '    static MoveReason ResolveBag')
$(Get-MoveSection '    static MoveReason ApplyMove' '    static Row Current')
$($methods -join "`n")
    static NetBody owner=new();
    static Container bag=new();
    static int applied,sends;
    static void Clear()=>Attempts.Clear();
    static void Send(Attempt a)=>sends++;
    static void ApplyRow(Row r)=>applied++;
    static string ContainerAlert(MoveReason r)=>null;
    static bool ConsumePredictedDrop(ushort id,byte v)=>false;
    static MoveReason ResolveBag(ushort id,byte v,out Container c){c=bag;return id==8?MoveReason.Ok:MoveReason.Taken;}
    static MoveReason ResolveBody(ushort id,byte v,out NetBody nb){nb=owner;return id==9?MoveReason.Ok:MoveReason.Taken;}
    static Item FindServerItem(ushort id,byte v,out MoveReason r){
        r=MoveReason.StillSyncing;return v==1?ItemSync.items[id]:null;
    }
    static Row Current(ushort id,byte v){
        var p=ItemSync.items[id].transform.parent;
        var row=new Row{item=id,itemVer=v};
        if(p==null)return row;
        row.destVer=1;row.net=9;
        if(p==bag.transform){row.data=1;row.net=8;}
        else if(p==owner.body.limb.transform)row.data=100;
        else if(p==owner.body.slots[0].transform)row.data=200;
        else if(p==owner.body.slots[1].transform)row.data=201;
        else row.data=UnresolvedRow;
        return row;
    }
    static Move To(ushort id,MoveKind kind,byte slot=0)=>new Move{item=id,itemVer=1,kind=kind,destSlot=slot,
        destNet=(ushort)(kind==MoveKind.World?0:kind==MoveKind.Bag?8:9),destVer=(byte)(kind==MoveKind.World?0:1)};
    static Item Add(ushort id,Transform parent=null){
        var i=new Item{id=id};i.transform.parent=parent;i.transform.localPosition=new(id);
        i.rb.simulated=parent==null;ItemSync.items[id]=i;return i;
    }
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    public static void Run(){
        Body b=owner.body;
        var a=Add(1,b.slots[0].transform);var second=Add(2);var displaced=Add(3,b.slots[1].transform);
        var worn=Add(4,b.limb.transform);var inside=Add(5,bag.transform);
        var before=ItemSync.items.ToDictionary(p=>p.Key,p=>p.Value.transform.parent);
        uint id=0;
        foreach(int fault in new[]{1,2,3}){
            ItemSync.fault=fault;
            foreach(var first in new[]{To(1,MoveKind.Slot,1),To(1,MoveKind.Worn),To(5,MoveKind.World),To(5,MoveKind.Slot)}){
                ItemSync.published.Clear();
                var r=Commit(b,1,++id,new(){first,To(2,MoveKind.Bag)},out bool terminal);
                Check(terminal && !r.accepted && r.reason!=MoveReason.Ok && r.rows.Count==(first.kind==MoveKind.World?2:3),"refusal");
                Check(_commit==0 && !_applying && ItemSync.SuppressContainerWrite==0,"guard");
                foreach(var i in ItemSync.items.Values)
                    Check(i.transform.parent==before[i.id] && i.transform.localPosition.x==i.id && i.rb.simulated==(before[i.id]==null),"origin");
                foreach(var row in r.rows)Check(ItemSync.published[row.item]==before[row.item] && row.data==Current(row.item,1).data,"publish");
            }
        }
        ItemSync.fault=0;
        var outsider=Add(6);
        ItemSync.afterLoad=()=>ItemSync.MoveToSlot(b,outsider,1);
        var changed=Commit(b,1,++id,new(){To(3,MoveKind.Bag),To(2,MoveKind.Slot,1)},out _);
        Check(!changed.accepted && b.GetItem(1)==outsider && second.transform.parent==null &&
            changed.rows.Find(r=>r.item==3).data==0,"unexpected occupant must not be evicted");
        ItemSync.afterLoad=null;ItemSync.SafeUnloadItem(outsider);ItemSync.MoveToSlot(b,displaced,1);
        var swap=new List<Move>{To(1,MoveKind.Slot,1),To(3,MoveKind.Slot)};
        var ok=Commit(b,1,++id,swap,out _);
        Check(ok.accepted && b.GetItem(0)==displaced && b.GetItem(1)==a,"swap");
        var conflict=Commit(b,1,++id,new(){To(1,MoveKind.Slot),To(3,MoveKind.Slot)},out _);
        Check(!conflict.accepted && b.GetItem(0)==displaced && b.GetItem(1)==a,"final mismatch");
        var stale=To(2,MoveKind.Bag);stale.itemVer=2;
        var wait=Commit(b,1,++id,new(){swap[0],stale},out bool done);
        Check(!done && wait.reason==MoveReason.StillSyncing,"stale generation");
        _session=1;Attempts[ok.attempt]=new Attempt{id=ok.attempt,moves=swap};Apply(ok);Apply(ok);
        Check(applied==2,"duplicate receipt");
        var book=BookFor(1,1);
        for(uint n=1;n<=65;n++)Store(book,new Receipt{attempt=n});
        Check(book.evicted==1 && book.receipts.Count==64 && BookFor(1,2).evicted==0,"eviction");
        Attempts[100]=new Attempt{id=100,moves=swap,expiresAt=8};
        Newest[1]=101;DropOlder(new Attempt{id=101});Time.realtimeSinceStartup=2;Tick();
        Check(sends==0 && Attempts[100].moves.Count==1,"partial retry");
        Time.realtimeSinceStartup=9;Tick();Check(Attempts.Count==0,"expiry");
        Console.WriteLine("PASS 12 rollback cases, swap, final mismatch, stale version, duplicate reply, eviction, supersession and expiry");
    }
}
"@
[MoveCommit]::Run()
