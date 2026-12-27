# Production methods, with a simulated clock, socket mapping and entity managers.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$src = "$PSScriptRoot/../ScavPrototypeMP"
$net = Get-Content "$src/Net/Net.cs" -Raw
$live = ($net -split '\r?\n' | Where-Object {$_ -match 'static bool (LiveServer|IsClient|IsServer) =>'}) -join "`n"
$reset = Get-FeedbackMethod Net/Net.cs ShutdownReset
$clearSleep = Get-FeedbackMethod ServerMain.cs ClearTogetherSleepTimeScale
$target = Get-FeedbackMethod Patches/SavesystemPatch.cs CheckTarget
$generation = Get-FeedbackMethod SyncSystems/WorldMP.cs ForSession
$snapshot = Get-Content "$src/Compatibility/WorldSnapshotTransfer.cs" -Raw
$snapshot = $snapshot.Substring($snapshot.IndexOf('internal static class WorldSnapshotTransfer'),$snapshot.IndexOf('internal static int Key(')-$snapshot.IndexOf('internal static class WorldSnapshotTransfer'))
$snapshot = $snapshot.Remove($snapshot.IndexOf('static LiteEntitySystem.'),$snapshot.IndexOf('static int nextKey')-$snapshot.IndexOf('static LiteEntitySystem.'))
$load = Get-FeedbackMethod Compatibility/WorldSnapshotTransfer.cs CurrentLoad
$bulk = Get-Content "$src/Net/BulkSendWindow.cs" -Raw
$bulk = $bulk.Substring($bulk.IndexOf('internal sealed class BulkSendWindow')).Replace('#endif','')
$send = Get-FeedbackMethod Net/SteamworksNet.cs SendThroughSteamSocket
$glass = (Get-FeedbackMethod Patches/Glass553.cs Prefix).Split('static bool Prefix',[StringSplitOptions]::RemoveEmptyEntries)
$privilege = Get-FeedbackMethod Content/KnownPersons.cs IsSteamUserPrivileged
foreach ($method in 'OnDestroy','DestroyCharacterIfNoLocal','Server_Kick') {
    if ((Get-FeedbackMethod Player.cs $method) -match 'SaveDisconnectState\(|DropAll|WriteForced\(') {throw "implicit save/drop in $method"}
}
Add-Type -TypeDefinition @"
#define FULLGAME
#pragma warning disable 0649, 0169, 8981, 0414
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using knetid=System.Int32;
using HSteamNetConnection=Socket;
class Socket { public static readonly Socket Invalid=new(); }
class GameObject {}
class WorldGeneration { public static WorldGeneration world=new(); }
class CustomYieldInstruction {}
class PlayerCamera {
    public enum SpeedType {Normal, UnconsciousFast}
    public static PlayerCamera main=new();
    public SpeedType curTimeScale;
}
class ServerMain {
    public static bool _togetherSleepTimeScale;
    const float SleepEnergySpeedMult=25f;
    $clearSleep
}
class Time {
    public static float timeScale;
    public static int frameCount;
    public static double realtimeSinceStartupAsDouble;
    public static float realtimeSinceStartup=>(float)realtimeSinceStartupAsDouble;
}
class SavesystemPatch { internal static string mpsavefolder="mp"; }
class WorldMP {
    static WorldGeneration world=>WorldGeneration.world;
    $generation
    public static void ClearGenerationState(){}
}
class ScavPlayer {
    public static object LocalPlayer;
    public static List<int> BodyToPlayerDict=new(),ClientIdToPlayerDict=new();
}
class BagPlace { public static void ForgetSession(){} }
class CraftCommit { public static int resets; public static void ClearAll()=>resets++; }
class MoveCommit { public static int resets; public static void Clear()=>resets++; }
class NetObjectRegistry { public static void ForgetSession(){} }
class ClientMain { public static void InvalidateGeneration(){} }
enum NetType { Client,Server }
class Net {
    public static object Transport,ClientLes,ServerEntityManager;
    public static object ClientEntityManager=>ClientLes;
    public static object EntityManager=>IsServer?ServerEntityManager:ClientEntityManager;
    public static bool IsRunning,IsRunningSteam,ShuttingDown,fail;
    public static NetType Type;
    $live
    $reset
    public static void Restart()=>ShutdownReset(true);
    static void ResetSession(bool keep){
        if(LiveServer)throw new Exception("shutdown accepted a save");
        if(fail)throw new IOException();
    }
}
$snapshot
    $load
    internal static bool Valid(string token)=>CurrentLoad(WorldGeneration.world,session,token);
    internal static void Seed(){Reset(true,"original");received=new byte[1][];incoming=new byte[1];}
    internal static bool Cleared=>!SnapshotMode && Token==null && received==null && incoming==null && session==null;
}
class log {public static bool verbose;}
class Plugin {public static class Logger {public static void LogError(string s){}}}
enum DeliveryMethod {Reliable}
class Peer {
    public Socket connection=new();
    public bool receiveClosed;
    public ulong m_SteamID=1;
    public Peer id=>this;
    public int GetPacketsCountInReliableQueue(int i,bool b)=>TransferTransport.count;
}
class Map<T> {public T target; public bool TryGet(int id,out T v){v=target;return id==1;} }
class TransportLiteNetLib {public Map<Peer> ClientIdToPeerDict=new(){target=new()};}
class Owner {public bool IsBound(int id)=>id==1;public bool CanSendBulk;}
class TransportSteamworks {
    public Map<ulong> SteamIDToClientIDDict=new(){target=1};
    public Owner OwnerConnection;
    internal Peer serverUser=new();
    internal Dictionary<ulong,Peer> connectionMapping=new();
    int ConvertDeliveryMethodToSteamNetworkingSendFlag(DeliveryMethod m)=>1;
    string BetterToStringFromSteamID(ulong id)=>id.ToString();
    internal int sends;
    void SubmitSend(Peer p,ReadOnlySpan<byte> data,int f)=>sends++;
    $send
}
class TransferTransport {
    public static int count;
    public static bool CanSendCheckpoint(ulong id)=>BulkSendWindow.HasRoom(count,0);
}
$bulk
public class BatchRegression {
    $target
    $privilege
    static bool Prefix$($glass[0])
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
    static bool Throws<T>(Action a) where T:Exception{try{a();return false;}catch(T){return true;}}
    static IEnumerator Steps(){yield return null;throw new Exception("old generation resumed");}
    public static void Run(){
        GameObject result=new();
        Check(Prefix("glassshards",ref result)&&!Net.LiveServer,"cold offline glass");
        Net.Type=NetType.Server;Net.IsRunning=true;Net.ServerEntityManager=new();
        CheckTarget(Path.Combine("mp","player"));
        Check(Throws<IOException>(()=>CheckTarget(Path.Combine("mp","..","vanilla"))),"forced save outside mp refused");
        ScavPlayer.LocalPlayer=new();ScavPlayer.BodyToPlayerDict.Add(1);ScavPlayer.ClientIdToPlayerDict.Add(2);
        Net.fail=true;
        Time.timeScale=25f;
        ServerMain._togetherSleepTimeScale=true;
        PlayerCamera.main.curTimeScale=PlayerCamera.SpeedType.UnconsciousFast;
        Check(Throws<IOException>(()=>Net.ShutdownReset())&&Net.IsClient&&!Net.IsRunning&&Net.EntityManager==null&&ScavPlayer.LocalPlayer==null&&ScavPlayer.BodyToPlayerDict.Count+ScavPlayer.ClientIdToPlayerDict.Count==0,"failed host shutdown clears live role and players");
        Check(!ServerMain._togetherSleepTimeScale && Time.timeScale==1f && PlayerCamera.main.curTimeScale==PlayerCamera.SpeedType.Normal,"failed shutdown releases together sleep");
        Check(Throws<InvalidOperationException>(()=>CheckTarget("mp/player"))&&Prefix("glassshards",ref result),"offline after host shutdown");
        Net.fail=false;Net.IsRunning=true;Net.ClientLes=new();
        WorldSnapshotTransfer.Seed();
        var steps=WorldMP.ForSession(Steps(),Net.EntityManager,WorldGeneration.world);
        Check(steps.MoveNext()&&WorldSnapshotTransfer.Valid("original")&&!WorldSnapshotTransfer.Valid("stale")&&!Prefix("glassshards",ref result),"live client and token");
        Net.Restart();Net.ClientLes=new();Net.IsRunning=true;
        Check(CraftCommit.resets==2 && MoveCommit.resets==2,"failed shutdown and immediate load restart both retire transactions");
        Check(!steps.MoveNext()&&!WorldSnapshotTransfer.Valid("original"),"old coroutine and load owner invalidated");
        Time.timeScale=0f;
        ServerMain._togetherSleepTimeScale=true;
        Net.ShutdownReset();
        Check(!ServerMain._togetherSleepTimeScale && Time.timeScale==0f,"client exit preserves another pause");
        Time.timeScale=25f;
        ServerMain.ClearTogetherSleepTimeScale();
        Check(Time.timeScale==25f,"unowned time scale preserved");
        Check(WorldSnapshotTransfer.Cleared&&Net.IsClient&&!Net.IsRunning,"full exit clears snapshot buffers");
        Net.Type=NetType.Server;Net.IsRunning=true;Net.ServerEntityManager=new();
        Check(Net.LiveServer&&WorldSnapshotTransfer.Cleared,"new server has no inherited snapshot");
        Check(!IsSteamUserPrivileged(0)&&!IsSteamUserPrivileged(ulong.MaxValue),"no implicit Steam administrator");
        var steam=new TransportSteamworks();
        Net.Transport=steam;
        var peer=steam.connectionMapping[1]=new();
        steam.SendThroughSteamSocket(1,new byte[1],1);
        steam.SendThroughSteamSocket(0,new byte[1],1);
        peer.receiveClosed=true;
        steam.SendThroughSteamSocket(1,new byte[1],1);
        peer.receiveClosed=false;peer.connection=Socket.Invalid;
        steam.SendThroughSteamSocket(1,new byte[1],1);
        Check(steam.sends==2,"no lobby, mapped sends only on live sockets");
        Check(BulkSendWindow.HasRoom(31,262143)&&!BulkSendWindow.HasRoom(32,0)&&!BulkSendWindow.HasRoom(0,262144)&&!BulkSendWindow.HasRoom(0,-1),"queue high water marks");
        for(int i=0;i<5;i++){
            int snap=new[]{1,4,16,32,32}[i],mod=new[]{1,2,3,8,64}[i];
            int left=snap*1048576,other=mod*1048576;
            var s=new BulkSendWindow(BulkSendWindow.SnapshotBurst);
            var m=new BulkSendWindow(BulkSendWindow.ModBurst);
            int peak=0;
            while(left>0||other>0){
                int a=0,b=0;
                while(left>0&&s.Ready(1)){TransferTransport.count++;left-=1000;a++;}
                while(other>0&&m.Ready(1)){TransferTransport.count++;other-=8192;b++;}
                if(a>5||b>2)throw new Exception("burst exceeded");
                peak=Math.Max(peak,++TransferTransport.count); // one gameplay message each frame
                int drained=Time.frameCount%5==0?2:8;
                TransferTransport.count=Math.Max(0,TransferTransport.count-drained);
                Time.frameCount++;Time.realtimeSinceStartupAsDouble+=1.0/30;
            }
            Check(peak<=33,"paced snapshot/mod MiB "+snap+"/"+mod+" peak "+peak);
        }
        steam.OwnerConnection=new Owner();
        var w=new BulkSendWindow(5);
        Check(!w.Ready(1),"owner queue full");
        steam.OwnerConnection.CanSendBulk=true;
        Check(w.Ready(1)&&Throws<IOException>(()=>w.Ready(2)),"owner resumes and disconnected peer rejected");
        Net.Transport=new TransportLiteNetLib();TransferTransport.count=32;
        Check(!w.Ready(1),"direct reliable queue full");
        Time.realtimeSinceStartupAsDouble+=31;
        Check(Throws<TimeoutException>(()=>w.Ready(1)),"stalled transfer bounded");
        w=new BulkSendWindow(5);TransferTransport.count=0;
        for(int i=0;i<30;i++){Time.frameCount++;Time.realtimeSinceStartupAsDouble+=20;w.Ready(1);}
        Time.realtimeSinceStartupAsDouble+=1;
        Check(Throws<TimeoutException>(()=>w.Ready(1)),"absolute deadline despite progress");
    }
}
"@
[BatchRegression]::Run()
