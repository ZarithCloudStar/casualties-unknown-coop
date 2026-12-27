$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$flight = Get-FeedbackMethod Compatibility/WorldSnapshotTransfer.cs Preflight
$check = Get-FeedbackMethod Compatibility/WorldObjectSnapshot.cs PreflightRestore
$restore = Get-FeedbackMethod Compatibility/WorldObjectSnapshot.cs Deserialize
if ([regex]::Matches("$flight $check $restore",'WorldObjectSnapshotData\.Decode\(').Count -ne 1 -or
    $restore -notmatch 'var document = PreflightRestore\(bytes\)' -or
    $check -notmatch 'BackgroundSnapshot.ValidateForRestore\(document\)' -or $check -notmatch 'return document;') {
    throw 'Expected one decode per preflight, preserving validation'
}
Add-Type @"
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
class WorldGeneration {
    public static WorldGeneration world=new();
    public int width=1,height=1;
    public byte[] tiles=new byte[1];
}
static class FluidManager { public static Dictionary<byte,int> WorldFluidToLiquidID=new(){{0,0}}; }
static class Net { public static bool IsClient=true; }
class Row { public int networkKey; }
class WorldObjectSnapshot {
    public int version=3;
    public Row[] objects={new Row{networkKey=1}},backgrounds={new Row{networkKey=2}};
    public static int calls;
    public static WorldObjectSnapshot doc=new();
    public static WorldObjectSnapshot PreflightRestore(byte[] bytes){calls++;return doc;}
}
public class SnapshotCases {
    static byte[] Inflate(byte[] data,int cells)=>data;
    $flight
    public static void Run(){
        byte[][] parts={new byte[1],new byte[1],new byte[1]};
        Preflight(parts);
        if(WorldObjectSnapshot.calls!=1) throw new Exception("duplicate preflight");
        foreach(int key in new[]{0,1}){
            WorldObjectSnapshot.doc.backgrounds[0].networkKey=key;
            try {Preflight(parts);throw new Exception("invalid key accepted");}
            catch(InvalidDataException){}
        }
        Console.WriteLine("PASS preflight, unique keys and missing/duplicate key rejection");
    }
}
"@
[SnapshotCases]::Run()
