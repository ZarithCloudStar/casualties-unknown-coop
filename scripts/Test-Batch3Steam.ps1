$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$send = Get-FeedbackMethod Net/SteamworksNet.cs SubmitSend
$fail = Get-FeedbackMethod Net/SteamworksNet.cs MarkReliableFailure
$flush = (Get-FeedbackMethod Net/SteamworksNet.cs FlushNagle).Split('public void FlushNagle(knetid')[0]
$peer = Get-FeedbackMethod Net/SteamworksNet.cs FlushPeer
Add-Type @"
using System;
using System.Collections.Generic;
static class Steamworks {
    public static class Constants {
        public const int k_nSteamNetworkingSend_Reliable=8, k_cbMaxSteamNetworkingSocketsMessageSizeSend=524288;
    }
}
enum EResult { k_EResultNoConnection, k_EResultOK, k_EResultLimitExceeded, k_EResultInvalidParam }
class SteamConnectionData {
    public int id=1, connection=1, reliableBytes;
    public Queue<byte[]> reliableSends=new();
    public string reliableFailure;
}
static class Time { public static double realtimeSinceStartupAsDouble=>0; }
static class Net { public static int ServerTick=>0; }
static class Plugin { public static class Logger {public static void LogWarning(string s){} } }
static class HSteamNetConnection { public const int Invalid=0; }
static class SteamNetworkingSockets {public static int calls; public static void FlushMessagesOnConnection(int c)=>calls++;}
static class SteamGameServerNetworkingSockets {public static int calls; public static void FlushMessagesOnConnection(int c)=>calls++;}
public class SteamCases {
    bool is_steamserver;
    Dictionary<ulong,SteamConnectionData> connectionMapping=new();
    $flush
    $peer
    double _nextUnreliableWarning;
    int sent, queued;
    EResult SendNative(int c, ReadOnlySpan<byte> b, int f){ sent++; return EResult.k_EResultOK; }
    EResult EnqueueReliable(SteamConnectionData p, ReadOnlySpan<byte> b, int f){ queued++; return EResult.k_EResultOK; }
    $send
    $fail
    public static void Run(){
        var transport=new SteamCases();
        transport.FlushNagle();
        transport.connectionMapping[1]=new();
        transport.connectionMapping[2]=new(){connection=0};
        transport.connectionMapping[3]=new(){reliableFailure="failed"};
        transport.FlushNagle();
        transport.is_steamserver=true;
        transport.FlushNagle();
        if(SteamNetworkingSockets.calls!=1 || SteamGameServerNetworkingSockets.calls!=1) throw new Exception("flush");
        Console.WriteLine("PASS empty, invalid, failed and active Steam peers");
        foreach(bool backlog in new[]{false,true})
        foreach(int length in new[]{524287,524288,524289}){
            var s=new SteamCases();
            var p=new SteamConnectionData();
            if(backlog) p.reliableSends.Enqueue(new byte[1]);
            var result=s.SubmitSend(p,new byte[length],8);
            bool ok=length<=524288;
            if(ok!=(result==EResult.k_EResultOK) || s.sent!=(ok&&!backlog?1:0) || s.queued!=(ok&&backlog?1:0)
                || (!ok && (p.reliableFailure==null || p.reliableSends.Count!=0))) throw new Exception($"length={length} backlog={backlog}");
            Console.WriteLine($"PASS length={length} backlog={backlog}");
        }
    }
}
"@
[SteamCases]::Run()
