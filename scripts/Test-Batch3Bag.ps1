$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$settle = Get-FeedbackMethod Optimizinator/BagPlace.cs Settle
$link = Get-FeedbackMethod Extras/ContainerLink.cs TryBag
$guard = Get-FeedbackMethod Optimizinator/Fixes/FixInvSync.cs RetryBlocked
Add-Type @"
#pragma warning disable 0649,8981
using System;
struct knetid {
    public ushort id;
    public knetid(ushort i){id=i;}
    public static implicit operator ushort(knetid k)=>k.id;
}
class Container {}
class Item {}
class Go {
    public T GetComponent<T>()=>default;
    public T GetComponentInChildren<T>(bool include)=>default;
}
class Field<T> {public T Value;}
class SyncInfo {
    public Field<byte> container_data1=new(){Value=1}, container_ver=new(){Value=2};
    public Field<knetid> container_netId=new(){Value=new knetid(7)};
    public bool ItemUnavailable, IsRemoved;
    public int syncId=3;
    public byte Version=2;
    public Go go=new();
    public Container container=new();
    public bool ThrowPredictionActive()=>MoveCommit.block==1;
}
static class NetObjectRegistry {
    public static SyncInfo current=new();
    public static bool TryGetSyncInfo(knetid id,out SyncInfo bag){bag=current;return true;}
}
static class ContainerLink { $link }
static class Net { public static bool IsRunning=true, IsClient=true; }
static class FixInvSync { public static bool InGame()=>true;
    $guard
}
static class MoveCommit {
    public static int block, depth;
    public static bool StaleDropSeat(SyncInfo s)=>block==2;
    public static bool Held(int id)=>block==3;
    public static bool StaleContainer(SyncInfo s)=>block==4;
    public static void PushApply()=>depth++;
    public static void PopApply()=>depth--;
}
static class ItemSync {
    public static bool HoldContainerReseat(SyncInfo s)=>MoveCommit.block==5;
    public static bool BrokenBag(SyncInfo s,Container c)=>false;
    public static void ParentTestChest(string a,Item i,Go g){}
}
public class BagCases {
    const int InBag=1;
    static Item ItemOf(SyncInfo s)=>new();
    static bool InThisBag(Item i,SyncInfo s)=>false;
    static void Warn(string s,Exception e){throw e;}
    static BagCases _force=new();
    static int calls;
    void Invoke(object a,object[] b){calls++;}
    $settle
    public static void Run(){
        var s=new SyncInfo();
        NetObjectRegistry.current.Version=3;
        Settle(s);
        NetObjectRegistry.current.Version=2;
        for(int b=5;b>=1;b--){MoveCommit.block=b; Settle(s);}
        if(calls!=0) throw new Exception("reused bag or local prediction overwritten");
        MoveCommit.block=0;
        Settle(s);
        if(calls!=1 || MoveCommit.depth!=0) throw new Exception("valid retry failed");
        Console.WriteLine("PASS version, five holds and released retry");
    }
}
"@
[BagCases]::Run()
