# Execute the production spawn/revive decisions and skill/prosthetic codecs without Unity.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/FeedbackMethods.ps1"
$src = "$PSScriptRoot/../ScavPrototypeMP"
$start = Get-Content "$src/Compatibility/StartChallenges.cs" -Raw
$start = $start.Substring($start.IndexOf('internal readonly struct'), $start.IndexOf('[HarmonyPatch') - $start.IndexOf('internal readonly struct'))
$player = 'ReviveCharacter','Server_ReviveCharacter','Server_RespawnCharacter','Server_HealCharacter' |
    ForEach-Object { Get-FeedbackMethod Player.cs $_ }
$med = Get-Content "$src/SyncSystems/Medical.cs" -Raw
$skills = $med.Substring($med.IndexOf('public struct CharacterSkillsStateSyncPacket'))
$skills = $skills.Substring(0,$skills.IndexOf('static void Notice')) + 'static void Notice(int from,int to,string stat) {} }'
# Reuse the client presentation branches, with only their Unity dependencies stubbed.
$eyes = $med.Substring($med.LastIndexOf('#if FULLGAME',$med.IndexOf('if ((eyeGone || body.eyeGone)')))
$eyes = $eyes.Substring(0,$eyes.IndexOf('body.brainHealth = brainHealth;'))
$wipe = $med.Substring($med.IndexOf('if (mindwiped && !body.IsMindwiped())'))
$wipe = $wipe.Substring(0,$wipe.IndexOf('if (!painkilled'))
$prosthetic = Get-Content "$src/Compatibility/ProstheticHealthState.cs" -Raw
$prosthetic = $prosthetic.Substring($prosthetic.IndexOf('internal unsafe struct')).Split('#endif')[0]
$patch = Get-Content "$src/Patches/Patches.cs" -Raw
$deferred = Get-Content "$src/Compatibility/DeferredPlayerSaveRestore.cs" -Raw
if ($patch -notmatch 'if \(restored\)\s*pb.plr.startChallengesResolved = true;\s*else if \(!pb.plr.IsLocal\)\s*StartChallenges.Initialize' -or
    $deferred -notmatch '(?s)fresh.Add\(player\).*pendingRestores--.*foreach \(var player in fresh\).*StartChallenges.Initialize' -or
    $med -notmatch '(?s)skills = new CharacterSkillsStateSyncPacket\(body\).*bothEyesGone = body.bothEyesGone.*mindwiped = body.IsMindwiped\(\).*body.bothEyesGone = bothEyesGone.*if \(mindwiped && !body.IsMindwiped\(\)\).*skills.Apply\(body\)' -or
    $med -notmatch '(?s)prosthetic = new ProstheticHealthState\(limb.prostheticInfo\).*prosthetic.Apply\(limb\)') {
    throw 'Missing fresh player or health packet hook'
}
Add-Type -CompilerOptions '/define:FULLGAME','/unsafe' -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
namespace Together;
$start
$skills
$prosthetic
public interface INetSerializeByMemcpy {}
class ScavPlayer {
    public bool checkpointRestoreFailed, startChallengesResolved;
    public State ServerPlayerState = new();
    public class State { public bool loaded_save; }
    public Body body = new();
    public NetBody netBody => body.nb;
    public ScavPlayer() { body.nb.plr = this; }
    void CreateCharacter() {}
    void Server_DropAllInventory() {}
    void Server_TeleportCharacter(Vector2 pos) {}
    $($player -join [Environment]::NewLine)
}
struct Vector2 {}
class NetBody { public ScavPlayer plr; public void StopPiggyback() {} }
static class ChipState { public static void ApplyGameplay(ScavPlayer p) {} }
static class RevivalControl {
    internal enum Path { Heal, Revive, Merchant, LayerTransition, Respawn }
    public static Path last;
    public static void Queue(ScavPlayer p,Path path) => last = path;
}
static class Net { public static bool IsServer = true; public static bool IsClient=>!IsServer; }
static class UnityEngine { public static class Object { public static void Destroy(object obj) {} } }
static class WorldMP { public static Dictionary<string,object> runSettings = new(); }
static class CasualtiesMultiplayerAPI {
    public static class BattleRoyale {
        public static Dictionary<string,object> preset;
        public static Dictionary<string,object> ResolveHostRunSettings(Dictionary<string,object> input) => preset ?? input;
    }
}
class WorldGeneration { public static WorldGeneration world = new(); public int biomeDepth; }
static class DeferredPlayerSaveRestore { public static bool InProgress; }
static class SaveSlots { public static bool LoadPrepared; }
static class PlayerCheckpoint {
    public static bool RestoringBody;
    public static void ClearClientCrafted() {}
    public static void ClearCrafted(NetBody nb) {}
}
static class Util { public static bool IsInWorld()=>true; public static bool IsBodyLocal(Body b)=>false; }
class Multiplayer {
    public static Multiplayer rules = new();
    public bool RespawnKeepSkills, RespawnKeepInventory=true;
}
public class Skills {
    public int STR=5, RES=6, INT=7;
    public float expSTR=8, expRES=9, expINT=10;
    public int updates;
    public void UpdateExpBoundaries()=>updates++;
}
class MindwipeScript { public bool active; }
class FacialExpression { public float eyeTimeHealed; }
class SkinArt { public static void RefreshRig(Body b) {} }
class Sprite { public object texture=>null; }
class Resources { public static T Load<T>(string name)=>default; }
class Material { public void SetTexture(string n,object v){} public void SetFloat(string n,float v){} }
class Limb {
    public struct ProstheticInfo {
        public bool hasProsthetic;
        public string itemId,destroyItem,appearancePath;
        public float forceChange,armorChange,r,g,b;
        public int maxHoles;
    }
    public ProstheticInfo prostheticInfo;
    public Material mat=>null;
    public Body body=>null;
    public int attachments;
    public void AttachProsthetic(ProstheticInfo info,bool isLoad) {
        if (!isLoad) throw new Exception("unsafe attachment");
        attachments++;
        prostheticInfo=info;
    }
}
class Item { public static Limb.ProstheticInfo PegLimbInfo()=>new(){hasProsthetic=true,itemId="peg"}; }
public class Body {
    public Skills skills = new();
    internal NetBody nb = new();
    internal bool alive=true, eyeGone, bothEyesGone, disfigured;
    internal FacialExpression face=new();
    internal Limb[] limbs=Enumerable.Range(0,15).Select(_=>new Limb()).ToArray();
    internal MindwipeScript mindWipe, destroy;
    internal int added;
    internal bool TryGetNetBody(out NetBody n) { n=nb; return true; }
    internal bool TryGetComponent(out MindwipeScript m) { m=mindWipe; return m!=null; }
    internal T GetComponentInChildren<T>()=> (T)(object)face;
    internal bool IsMindwiped()=>mindWipe?.active==true;
    internal T GetOrAddComponent<T>() where T:new()=>mindWipe is T existing ? existing : AddComponent<T>();
    internal Body gameObject => this;
    internal T AddComponent<T>() where T:new() { added++; return new T(); }
    internal void ResetMind()=>skills=new();
    internal void ResetHealth(bool unmindwipe) {
        alive=true;
        eyeGone=bothEyesGone=false;
        if (unmindwipe) destroy=mindWipe;
    }
    internal void EndFrame() { if (destroy==mindWipe) mindWipe=null; destroy=null; }
}
static class MedicalSync {
    internal static int forced;
    internal static Body client;
    static void ApplyClient(Body body,bool eyeGone,bool bothEyesGone,bool eyesHealed,bool mindwiped) {
        bool is_local=true, disfigured=false;
        $eyes
        $wipe
    }
    public static void ForceHealth(NetBody nb)=>Server_SendCharacterHealth(nb,true);
    public static void Server_QueueSendCharacterHealth(NetBody nb,bool force)=>Server_SendCharacterHealth(nb,force);
    public static void Server_SendCharacterHealth(NetBody nb,bool force=false) {
        if (!force) return;
        forced++;
        Body b=nb.plr.body;
        client=new Body { alive=b.alive, mindWipe=new(){active=false} };
        Net.IsServer=false;
        try { ApplyClient(client,b.eyeGone,b.bothEyesGone,b.face.eyeTimeHealed>350,b.IsMindwiped()); }
        finally { Net.IsServer=true; }
        new CharacterSkillsStateSyncPacket(b).Apply(client);
        for (int i=0;i<15;i++) new ProstheticHealthState(b.limbs[i].prostheticInfo).Apply(client.limbs[i]);
    }
}
public static class ChallengeTests {
    static readonly string[] keys={"mindwiped","zeroskills","blind","amputee"};
    static void Check(bool ok,string label) {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static bool All(Body b) => b.alive && b.mindWipe?.active==true && b.eyeGone && b.bothEyesGone &&
        b.face.eyeTimeHealed>350 && b.skills.STR==0 && b.skills.RES==0 && b.skills.INT==0 &&
        b.skills.expSTR==0 && b.skills.expRES==0 && b.skills.expINT==0 && b.skills.updates>0 &&
        new[]{3,6,9,12}.All(i=>b.limbs[i].prostheticInfo.hasProsthetic && b.limbs[i].prostheticInfo.itemId=="peg");
    public static void Run() {
        var all=keys.ToDictionary(k=>k,k=>(object)true);
        WorldMP.runSettings=all;
        var host=new ScavPlayer();
        StartChallenges.Initialize(host.body);
        Check(All(host.body),"host initial spawn");
        WorldGeneration.world.biomeDepth=5;
        var p=new ScavPlayer();
        Net.IsServer=false;
        StartChallenges.Initialize(p.body,p);
        Net.IsServer=true;
        DeferredPlayerSaveRestore.InProgress=true;
        StartChallenges.Initialize(p.body,p);
        DeferredPlayerSaveRestore.InProgress=false;
        Check(!p.startChallengesResolved && p.body.skills.INT==7,"client and deferred restore excluded");
        StartChallenges.Initialize(p.body,p);
        Check(All(p.body) && All(MedicalSync.client),"fresh nonzero depth after deferred restore and forced health");
        p.body.skills.STR=4;
        StartChallenges.Initialize(p.body,p);
        Check(p.body.skills.STR==4,"duplicate initialization keeps earned progress");
        p.body=new Body();
        StartChallenges.Initialize(p.body,p);
        Check(p.body.skills.INT==7 && p.body.mindWipe==null,"replacement body is not a fresh admission");
        p=new ScavPlayer();
        p.ServerPlayerState.loaded_save=true;
        StartChallenges.Initialize(p.body,p);
        Check(p.body.skills.STR==5 && !p.body.eyeGone && p.body.mindWipe==null,"loaded checkpoint keeps saved progress");
        p.startChallengesResolved=true;
        p.Server_HealCharacter();
        Check(p.body.skills.INT==7 && !p.body.eyeGone,"living heal does not reimpose challenges");
        foreach (bool keep in new[]{false,true}) {
            Multiplayer.rules.RespawnKeepSkills=keep;
            for (int i=0;i<4;i++) {
                int before=MedicalSync.forced;
                p.body.alive=false;
                p.body.skills.STR=9;
                if (i==0) p.Server_ReviveCharacter(true,true);
                if (i==1) p.Server_RespawnCharacter(default,true,true);
                if (i==2) p.Server_RespawnCharacter(default,true);
                if (i==3) p.Server_HealCharacter();
                p.body.EndFrame();
                var path=new[]{RevivalControl.Path.Revive,RevivalControl.Path.Merchant,RevivalControl.Path.LayerTransition,RevivalControl.Path.Heal}[i];
                Check(RevivalControl.last==path && All(p.body) && MedicalSync.forced>before && All(MedicalSync.client) &&
                    p.body.added==1 && p.body.limbs.Sum(l=>l.attachments)==4,"loaded player "+path+" keepSkills="+keep);
            }
        }
        p.body.limbs[3].prostheticInfo.itemId="custom";
        p.body.alive=false;
        p.Server_RespawnCharacter(default);
        Check(p.body.limbs[3].prostheticInfo.itemId=="custom" && MedicalSync.client.limbs[3].prostheticInfo.itemId=="custom" &&
            p.body.limbs[3].attachments==1,"ordinary respawn preserves existing custom prosthesis");
        foreach (string key in keys) {
            CasualtiesMultiplayerAPI.BattleRoyale.preset=new(){{key,true}};
            var fresh=new ScavPlayer();
            StartChallenges.Initialize(fresh.body,fresh);
            var b=fresh.body;
            Check((b.mindWipe!=null)==(key=="mindwiped") && (b.skills.STR==0)==(key=="zeroskills") &&
                (b.skills.INT==0)==(key=="mindwiped" || key=="zeroskills") && b.eyeGone==(key=="blind") &&
                b.limbs[3].prostheticInfo.hasProsthetic==(key=="amputee"),"resolved host setting "+key);
        }
        CasualtiesMultiplayerAPI.BattleRoyale.preset=null;
        p=new ScavPlayer();
        p.body.alive=false;
        SaveSlots.LoadPrepared=true;
        p.Server_ReviveCharacter();
        SaveSlots.LoadPrepared=false;
        PlayerCheckpoint.RestoringBody=true;
        StartChallenges.Initialize(p.body,p);
        PlayerCheckpoint.RestoringBody=false;
        Check(!p.startChallengesResolved && p.body.skills.STR==5,"load-time revival and checkpoint excluded");
        p.checkpointRestoreFailed=true;
        StartChallenges.Initialize(p.body,p);
        Check(!p.startChallengesResolved,"failed checkpoint is not a new player");
        WorldMP.runSettings=new();
        p.body.alive=false;
        p.body.mindWipe=new(){active=true};
        p.Server_ReviveCharacter(true,true);
        p.body.EndFrame();
        Check(p.body.mindWipe==null && p.body.skills.INT==7 && !p.body.eyeGone,"ordinary unmindwipe unchanged");
    }
}
"@
[Together.ChallengeTests]::Run()
