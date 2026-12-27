$ErrorActionPreference='Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$lib=(Resolve-Path "$PSScriptRoot/../libs/dlls/LiteNetLib.dll").Path
Add-Type -Path $lib
$src=(Get-Content "$PSScriptRoot/../ScavPrototypeMP/Net/ExtraNet.cs" -Raw).Replace('using CasualtiesTogetherUtils;','')
$put=Get-FeedbackMethod Net/Net.cs PutAny
$get=Get-FeedbackMethod Net/Net.cs GetAny
$bytes=[regex]::Match((Get-FeedbackMethod Net/Net.cs Get),'(?s)public static void Get\(this NetDataReader reader, out byte\[\] result\).*?\n    }').Value
$simple=Get-FeedbackMethod Util.cs IsSimpleType
Add-Type -ReferencedAssemblies (@($lib)+(Get-ChildItem "$PSHOME/ref/*.dll").FullName) -TypeDefinition @"
using System.IO;
$src
public static class RoundTrips {
    $put
    $get
    $bytes
    $simple
    struct Test {public int count; public bool a,b,c,d,e,f,g,h,i; public string name;}
    static void Check(bool ok,string path){if(!ok)throw new Exception(path);}
    public static void Run(){
        var errors=new List<string>();
        void Try(string path,Action test){
            try {test();Console.WriteLine("PASS "+path);}
            catch(Exception ex){errors.Add(path+" "+ex.Message);}
        }
        var sample=new Test{count=721,name="demo",a=true,b=false,c=true,d=true,e=false,f=true,g=false,h=false,i=true};
        foreach(bool packed in new[]{true,false})
        foreach(bool byOut in new[]{true,false})Try("struct packed="+packed+" out="+byOut,()=>{
            var writer=new NetDataWriter();
            if(packed)ExtraNetBoolPacked.PutReflected(writer,sample);else writer.PutReflected(sample);
            writer.Put(12345);
            var reader=new NetDataReader(writer.CopyData());
            Test actual;
            if(packed){
                if(byOut) ExtraNetBoolPacked.GetReflected(reader,out actual);
                else actual=ExtraNetBoolPacked.GetReflected<Test>(reader);
            }else{
                if(byOut) reader.GetReflected(out actual);
                else actual=reader.GetReflected<Test>();
            }
            Check(actual.Equals(sample) && reader.GetInt()==12345 && reader.AvailableBytes==0,"values or offset");
        });
        foreach(int n in new[]{0,4,65535,65536}) Try("byte[] "+n,()=>{
            var writer=new NetDataWriter();
            var value=Enumerable.Repeat((byte)7,n).ToArray();
            try {writer.PutAny(value);}catch(InvalidDataException) when(n==65536 && writer.Length==0){return;}
            writer.Put(12345);
            var reader=new NetDataReader(writer.CopyData());
            Check(n<=65535 && reader.GetAny(out byte[] data) && data.SequenceEqual(value) &&
                reader.GetInt()==12345 && reader.AvailableBytes==0,"values or offset");
        });
        if(errors.Count!=0)throw new Exception(string.Join(" / ",errors));
    }
}
"@
[Together.RoundTrips]::Run()
