$ErrorActionPreference='Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$file='Compatibility/LoadReconnect.cs'
$src=Get-Content "$PSScriptRoot/../ScavPrototypeMP/$file" -Raw
$fields=$src.Substring($src.IndexOf('    sealed class ClientWait'),$src.IndexOf('    static LoadReconnectWindow window')-$src.IndexOf('    sealed class ClientWait'))
$window=Get-Content "$PSScriptRoot/../ScavPrototypeMP/Compatibility/LoadReconnectWindow.cs" -Raw
$methods=foreach($name in 'Tick','FailClient','Observe','StartWait','ClientConnectionLost','FinishClientIfReady','ParseState','DeferLes'){
    Get-FeedbackMethod $file $name
}
Add-Type @"
#define FULLGAME
#pragma warning disable 0649,0414,8981
using System.Net;
$window
class TransportLiteNetLib {public bool ConnectLoadPeer(IPEndPoint p)=>true;}
class TransportSteamworks {
    public bool HasLoadListenSocket=true;
    public bool CreateClientSocket()=>true;
    public void SendClientIntroWhenConnected(){}
    public void DetachLoadPeer(){}
}
class CSteamID {public CSteamID(ulong x){}public ulong m_SteamID=2;}
static class KSteam {public static bool IS_IN_LOBBY=true;public static CSteamID LobbyId;}
static class SteamMatchmaking {
    public static CSteamID GetLobbyOwner(CSteamID id)=>new(2);
    public static void RequestLobbyData(CSteamID id){}
    public static string GetLobbyData(CSteamID id,string key)=>"";
}
class ScavPlayer {public static ScavPlayer LocalPlayer;public object body;}
class WorldGeneration {public static WorldGeneration world;public WorldGeneration loadingObject;public bool activeSelf;}
static class WorldSnapshotTransfer {public static bool Failed;}
static class SharedMain {public static bool LocalWorldIsGenerating;}
static class SaveSlots {public static void CancelLoad()=>throw new Exception();}
static class LoadReconnectLoading {
    public static void Tick(){}public static void CacheWorldLoading(){}public static void Show(int t,string s){}
    public static void Hide(bool keepGenerationInput=false){}public static void Update(int n){}
}
static class Lang {public static string Get(string key)=>key;}
static class ServerMain {public static void ClearTogetherSleepTimeScale(){}}
static class Multiplayer {public static void DoMultiplayerStatusMessageLog(string s){}public static void DoMultiplayerStatusMessageError(string s){}}
static class SteamLobbyRecovery {public static string TimeoutMessage,WaitLabel,EndedMessage;}
static class log {public static void l(string s){} public static void error(string s){}}
static class Util {public static bool IsInWorld()=>false;public static bool IsWorldGenerated()=>true;}
static class Time {public static float timeScale;}
static class UIMainMenu {public static void SetOpen(bool b){}}
class SceneManager {public int handle;public static SceneManager GetActiveScene()=>new();public static void LoadScene(string s){}}
static class Net {
    public static bool IsRunning=true,IsHost=false;
    public static object Transport=new TransportLiteNetLib();
    public static void ShutdownReset()=>throw new Exception("room lost");
    public static void RestartClientSessionForLoad(){}
}
static class ScavEntityTypesMap {public static Action<byte[]> ReceiveLesBytes;}
public static class ReconnectCases {
    $fields
    static ClientWait client;
    static float? previousTimeScale;
    static LoadReconnectWindow window=new();
    static double Now=1;
    static bool HostLoading=false,saveCompleted=false,HoldClientSimulation=false;
    static bool Returning=>client?.Dialing==true;
    static bool Detached=>client!=null && !client.Dialing;
    static int[] DirectDelays={1,2,3,5};
    static List<int> members=new();
    const string HostFailedRejection="host", InvalidTicketRejection="ticket",WindowKey="w";
    const ushort Poll=10;
    static object hostMenuCover;
    static bool HasHostLobby()=>true;
    static bool Publish(string s)=>true;
    static void DisconnectPeer(){}
    static void ReleaseFreeze(){}
    static void ReturnToMenu(){}
    static void SendProbe(TransportLiteNetLib t,ClientWait w,ushort code){}
    $($methods -join "`n")
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    public static void Run(){
        Guid first=Guid.NewGuid(),retry=Guid.NewGuid();
        var w=client=new ClientWait{Secret=Guid.NewGuid(),Token=first,Dialing=true,Deadline=90};
        w.Failure=LoadReconnectFailure.HostFailed; Tick();
        Check(w.Failed && Detached,"failure keeps room");
        Now=100;
        Observe(w,LoadReconnectState.Ready,retry,Guid.NewGuid());Tick();
        Check(Detached && !w.Ready,"unrelated token");
        Observe(w,LoadReconnectState.Ready,retry,first);Tick();
        Check(!Detached && w.Dialing && !w.Failed && w.Token==retry,"retry after host failure");
        Console.WriteLine("PASS HostFailed, unrelated token ignored, same-room retry after old deadline");
        int count=0;
        HoldClientSimulation=true;DeferLes(new byte[]{1});DeferLes(new byte[]{2});HoldClientSimulation=false;
        ScavEntityTypesMap.ReceiveLesBytes=data=>{count++;ClientConnectionLost();};
        Tick();
        Check(count==1 && Detached && w.DeferredLes.Count==0 && w.DeferredBytes==0,"disconnect during drain");
        Now+=2;Tick();Check(w.Dialing,"redial");
        HoldClientSimulation=true;DeferLes(new byte[]{3});DeferLes(new byte[]{4});HoldClientSimulation=false;
        ScavEntityTypesMap.ReceiveLesBytes=data=>{Check(data[0]==count+2,"order");count++;};
        Tick();Check(count==3 && w.DeferredBytes==0,"ordered drain");
        w.WorldLoading=w.Baseline=true;Tick();Check(client==null,"finished");
        Console.WriteLine("PASS disconnect callback during drain, redial and fresh ordered batch");
    }
}
"@
[Together.ReconnectCases]::Run()
