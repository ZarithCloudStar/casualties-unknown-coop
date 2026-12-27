$ErrorActionPreference='Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$file='Extras/CraftCommit.cs'
$src=Get-Content "$PSScriptRoot/../ScavPrototypeMP/$file" -Raw
$fields=$src.Substring($src.IndexOf('public enum CraftReason'),$src.IndexOf('    internal static void TryClick')-$src.IndexOf('public enum CraftReason'))
$methods=foreach($name in 'HandleServer','CraftsFor','Store','DenyAndSend','Hold','Fold','Release','SendAttempt','OnReceipt','ClearAll','ReasonText'){
    Get-FeedbackMethod $file $name
}
Add-Type @"
#pragma warning disable 0649,0414,0169,8981
using System;
using System.Collections.Generic;
using knetid=System.UInt16;
namespace UnityEngine { static class Random { public static int Range(int a,int b)=>42; } }
class Item {}
class NetBody {}
class Body { public bool conscious=true; }
class ScavPlayer {
    public ushort playerId=7;
    public Body body=new();
    public static bool TryGetPlayerAndNetBodyFromClientId(ushort id,out ScavPlayer p,out NetBody b){
        p=new(); b=new(); return true;
    }
}
class Recipe {}
static class Recipes { public static List<Recipe> recipes=new(){new()}; }
class NetDataReader {}
class NetDataWriter { public void Put(uint value){} public void PutArray(ushort[] ids){} }
enum NetmsgId { SERVER_PlayerCamera_TryCraft }
enum DeliveryMethod { ReliableOrdered }
static class Net {
    public static bool IsRunning=true, IsServer=false;
    public static NetDataWriter CreateWriter(NetmsgId id)=>new();
    public static int sends;
    public static void Client_Send(DeliveryMethod method,NetDataWriter writer)=>sends++;
}
static class Time { public static float realtimeSinceStartup; }
static class Util { public static int alerts; public static void DoAlert(string text)=>alerts++; }
$fields
$($methods -join "`n")
    static int commits, sends, applied, made;
    static Receipt reply;
    static Receipt Commit(NetBody pb,uint session,uint id,Recipe recipe,ushort[] ids){
        commits++;
        if(id==66)throw new InvalidOperationException();
        return Store(CraftsFor(7,session),new Receipt{session=session,attempt=id,accepted=true});
    }
    static Receipt Deny(uint session,uint id,CraftReason reason,ushort[] ids,NetBody pb,Recipe recipe)
        =>new Receipt{session=session,attempt=id,reason=reason};
    static void SendReceipt(ushort player,Receipt r){reply=r;sends++;}
    static Receipt ReadReceipt(NetDataReader reader)=>reply;
    static void ApplySpend(Receipt r)=>applied++;
    static void NoteMade(Receipt r)=>made++;
    static void Tombstone(Receipt r){}
    static void RefreshIfOpen(){}
    static void ExpireGates(){}
    static void ExpireTombstones(){}
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    static void Start(){
        var a=new Attempt{session=_session,id=_next++,sentAt=Time.realtimeSinceStartup,claims=new(){
            new Claim{exclusive=true,syncId=1}, new Claim{syncId=2,condition=2,liquidId="water",liquid=3}}};
        Hold(a);SendAttempt(a);
    }
    public static void Run(){
        Tick(); Start(); _stepOpen=true; _stepAttempt=1;
        for(int t=1;t<=600;t++){Time.realtimeSinceStartup=t;Tick();}
        Check(Net.sends==6 && Util.alerts==1 && _stepDone && !_stepResult.Pending && !_stepResult.Accepted
            && _stepResult.Reason==CraftReason.StillSyncing,"retry deadline / step");
        Check(Attempts[1].timedOut && Exclusive.Contains(1) && ConditionHold[2]==2 && LiquidHold[2]["water"]==3,"lost hold");
        Console.WriteLine("600s: 1 initial + 5 retries, timeout once, holds retained");
        HandleServer(9,42,1,0,null); HandleServer(9,42,1,0,null);
        Check(commits==1 && sends==2,"duplicate submission");
        OnReceipt(null);OnReceipt(null);
        Check(applied==1 && made==1 && _stepResult.Accepted && Attempts.Count+Exclusive.Count+ConditionHold.Count+LiquidHold.Count==0,"late receipt");
        for(uint i=2;i<=65;i++){Start();HandleServer(9,42,i,0,null);OnReceipt(null);}
        Check(!Seen.Contains(1) && ServerCrafts[7].receipts.Count==64,"eviction");
        HandleServer(9,42,1,0,null);
        reply=new Receipt{session=42,attempt=1,accepted=true};OnReceipt(null);
        Check(commits==65 && sends==66 && made==65 && applied==65,"evicted replay");
        try { HandleServer(9,42,66,0,null); } catch(InvalidOperationException){}
        HandleServer(9,42,66,0,null);
        Check(commits==66,"replayed after exception");
        Start();_next+=64;int before=Net.sends;Time.realtimeSinceStartup+=2;Tick();
        Check(Net.sends==before && Attempts[66].timedOut,"older host window");
        Net.IsRunning=false;Tick();
        Check(Attempts.Count+Exclusive.Count+ConditionHold.Count+LiquidHold.Count+ServerCrafts.Count==0 && !_stepOpen,"session cleanup");
        HandleServer(9,43,1,0,null);Check(commits==67,"fresh session");
        Console.WriteLine("PASS late/duplicate receipt, 64-entry eviction, exception, legacy window, disconnect");
    }
}
"@
[CraftCommit]::Run()
