$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$receive=Get-FeedbackMethod SyncSystems/TilemapSync.cs ClientReceiver_WorldFluidTilemapChunk
Add-Type @"
#define FULLGAME
#pragma warning disable 8981
using System;
using knetid=System.Int32;
class ClientReceiverAttribute:Attribute { public ClientReceiverAttribute(byte id){} }
enum NetmsgId { CLIENT_WorldFluidTilemapChunk }
static class FluidManager { public static object main=new(); }
static class WorldSnapshotTransfer { public static bool BlockClientObjects; }
static class Util { public static byte[] DecompressDeflate(byte[] data)=>data; }
record struct Vector2Int(int x,int y){
    public static Vector2Int operator *(Vector2Int p,int k)=>new(p.x*k,p.y*k);
}
namespace LiteNetLib.Utils {
    class NetDataReader(byte corner,int size) {
        public void Get(out byte b)=>b=corner;
        public void Get(out byte[] data){data=new byte[size];Array.Fill(data,(byte)9);}
    }
}
public class FluidCases {
    const int SYNCCHUNK_TILESIZE=32;
    static object world=new();
    static bool instantiatingWorld;
    static byte[,] fluid=new byte[64,64];
    $receive
    public static void Run(){
        instantiatingWorld=true;
        ClientReceiver_WorldFluidTilemapChunk(0,new(1,1024));
        instantiatingWorld=false;
        WorldSnapshotTransfer.BlockClientObjects=true;
        ClientReceiver_WorldFluidTilemapChunk(0,new(1,1024));
        WorldSnapshotTransfer.BlockClientObjects=false;
        ClientReceiver_WorldFluidTilemapChunk(0,new(2,1024));
        ClientReceiver_WorldFluidTilemapChunk(0,new(1,1023));
        ClientReceiver_WorldFluidTilemapChunk(0,new(1,1025));
        foreach(byte b in fluid) if(b!=0) throw new Exception("partial write");
        ClientReceiver_WorldFluidTilemapChunk(0,new(1,1024));
        if(fluid[32,32]!=9 || fluid[63,63]!=9 || fluid[31,31]!=0) throw new Exception("last chunk");
        Console.WriteLine("PASS generation, snapshot, bounds, length and last fluid chunk");
    }
}
"@
[FluidCases]::Run()
