$ErrorActionPreference='Stop'
$archive=Get-Content "$PSScriptRoot/../ScavPrototypeMP/HostTransfer/TransferArchive.cs" -Raw
$refs=@("$PSHOME/Newtonsoft.Json.dll")+(Get-ChildItem "$PSHOME/ref/*.dll").FullName
Add-Type -CompilerOptions /nowarn:1701 -ReferencedAssemblies $refs -TypeDefinition @"
#define FULLGAME
$archive
namespace Together {
static class SavedLayerModifier {public const string GravityKey="gravity";}
static class TpDoors {public const string SaveKey="TPDOORS";}
static class SaveSystem {
    public static byte[] Zip(string text) {
        using var stream=new MemoryStream();
        using(var gz=new GZipStream(stream,CompressionMode.Compress))gz.Write(Encoding.ASCII.GetBytes(text));
        return stream.ToArray();
    }
}
public static class TransferCases {
    static string Id()=>Guid.NewGuid().ToString("N");
    public static void Run(string root){
        var players=new ulong[]{11,22};
        foreach(var id in players){
            var dir=Directory.CreateDirectory(Path.Combine(root,"STEAM_"+id));
            var save=new JObject{["biome"]=6,["player"]=id,["endingFlow"]=new JObject{["cargoOwner"]="STEAM_11"}};
            File.WriteAllBytes(Path.Combine(dir.FullName,"save.sv"),SaveSystem.Zip(save.ToString()));
        }
        var rules=new JObject{["LEVEL"]=true,["PLRPOSE"]=new JObject(),["TPDOORS"]=1,["gravity"]=2};
        File.WriteAllText(Path.Combine(root,"mp_rules.json"),rules.ToString());
        string bindings="seed=42\n42|s:11|2|0\n42|s:22|1|1\n";
        string filename="character_choices.txt";
        File.WriteAllText(Path.Combine(root,filename),bindings);
        File.WriteAllText(Path.Combine(root,"world_objects.bin"),"old");
        File.WriteAllText(Path.Combine(root,"qol_worldgen_state.txt"),"old");
        TransferArchive.NormalizeSource(root,11,5,players,Id());
        string recipient=TransferArchive.Stage(TransferArchive.Build(root,22,5,players),root,Id());
        TransferArchive.ValidateCheckpoint(recipient,22,5,players);
        foreach(string dir in new[]{root,recipient}){
            if(!File.Exists(Path.Combine(dir,filename)) || File.ReadAllText(Path.Combine(dir,filename))!=bindings)
                throw new Exception("character and chip bindings lost in "+dir);
            var header=JObject.Parse(File.ReadAllText(Path.Combine(dir,"mp_rules.json")));
            if(header["PLRPOSE"]!=null || header["TPDOORS"]!=null || header["gravity"]!=null ||
               File.Exists(Path.Combine(dir,"world_objects.bin")) || File.Exists(Path.Combine(dir,"qol_worldgen_state.txt")))
                throw new Exception("old layer state carried over");
            if(TransferArchive.ReadSave(Path.Combine(dir,"save.sv"))["endingFlow"]["cargoOwner"].ToString()!="STEAM_11")
                throw new Exception("embedded ending lost");
        }
        var legacy=Path.Combine(root,"STEAM_11");
        if(!File.Exists(Path.Combine(legacy,"save.sv")))throw new Exception("missing player");
        Console.WriteLine("PASS normalized source and recipient keep character/chip bindings and embedded ending without old layer state");
    }
}
}
"@
[Together.TransferCases]::Run([IO.Path]::GetFullPath("$PSScriptRoot/../build/coop4-tests/handoff-$([guid]::NewGuid())/working"))
