$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$lib=(Resolve-Path "$PSScriptRoot/../libs/dlls/LiteNetLib.dll").Path
Add-Type -Path $lib
$compress=Get-FeedbackMethod Net/Net.cs CompressWriter
$get=(Get-FeedbackMethod Net/Net.cs Get)
$vector=[regex]::Match($get,'(?s)public static void Get\(this NetDataReader reader, out Vector2\[\] result\).*?\n    }').Value
if(!$vector){throw 'missing Vector2 reader'}
Add-Type -ReferencedAssemblies (@($lib)+(Get-ChildItem "$PSHOME/ref/*.dll").FullName) -TypeDefinition @"
using System;
using System.IO;
using LiteNetLib.Utils;
public enum NetmsgId:ushort { Test }
public record struct Vector2(float x,float y);
static class Util { public static byte[] Compress(byte[] data)=>data; }
static class FixCompressWriter { public static bool Apply(NetDataWriter w,int i)=>false; }
public static class LengthCases {
    static byte[] CopyData(NetDataWriter w,int start)=>w.CopyData()[start..];
    $compress
    $vector
    public static void Run(){
        foreach(int n in new[]{65535,65536}){
            var w=new NetDataWriter();
            w.Put((ushort)7); w.Put(new byte[n]);
            try {
                w.CompressWriter();
                var reader=new NetDataReader(w.CopyData());
                if(n!=65535 || reader.GetUShort()!=7 || reader.GetBytesWithLength().Length!=n) throw new Exception("truncated");
            } catch(InvalidDataException) when(n==65536 && w.Length==n+2){}
        }
        foreach(int n in new[]{-1,0,1,2,100000}){
            var w=new NetDataWriter();
            w.Put(n); w.Put(2f); w.Put(3f);
            try {
                new NetDataReader(w.CopyData()).Get(out Vector2[] v);
                if(n<0 || n>1 || v.Length!=n || (n==1 && v[0].y!=3)) throw new Exception("array");
            } catch(InvalidDataException) when(n<0 || n>1){}
        }
        Console.WriteLine("PASS 65535/65536 and vector count/remaining bytes");
    }
}
"@
[LengthCases]::Run()
