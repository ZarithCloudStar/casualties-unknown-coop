$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
$parse = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithPreprocessorSymbols([string[]]@('FULLGAME'))
function Get-ProductionMethods($file, $class, [string[]]$names) {
    $path = Join-Path $PSScriptRoot "../ScavPrototypeMP/$file.cs"
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path), $parse)
    $type = $tree.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] -and $_.Identifier.Text -eq $class
    }
    $members = @($type.Members | Where-Object { $_.Identifier.Text -in $names })
    if ($members.Count -ne $names.Count) { throw "Missing or ambiguous members in $class" }
    ($members | ForEach-Object ToString) -join "`n"
}
# Compile the shipping binding and CreateObject against a memory scene. No Unity process or saves.
$binding = Get-ProductionMethods Compatibility/WorldSnapshotTransfer WorldSnapshotTransfer @(
    'Key','Track','Brief','WriteKey','TryAdopt','MarkNetworkInstance','FinishReplacement',
    'RefreshForLateJoin','Pack','BlockClientObjects','ClientAbortingThisFrame')
$create = Get-ProductionMethods Net/ScavLiteEntitySystem SyncInfo @('CreateObject')
$bind = Get-ProductionMethods Compatibility/EndingLabObjects EndingLabObjects @('Bind')
$register = Get-ProductionMethods Fullgame/LayerBuildingStream LayerBuildingStream @('Register','IsSlimTurret')
$guard = Get-ProductionMethods Compatibility/ItemUpdateAffectGuard ItemUpdateAffectGuard @('Prefix')
$code = @"
#define FULLGAME
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
namespace UnityEngine {
    public static class Object {
        public static void Destroy(GameObject o) {
            o.destroyed = true;
            foreach (var child in o.children) Destroy(child);
        }
    }
    public class GameObject {
        public string name, resource;
        public int position = 0;
        public bool destroyed, active = true, critical;
        public GameObject transform => this;
        public GameObject parent;
        public readonly List<GameObject> children = new();
        public int childCount => children.Count;
        public GameObject GetChild(int i) => children[i];
        public void SetParent(GameObject p, bool keep) { parent?.children.Remove(this); parent = p; p?.children.Add(this); }
        public GameObject(string id) { name = resource = id; }
        public void SetActive(bool value) => active = value;
        readonly Dictionary<Type,object> parts = new();
        public T GetComponent<T>() where T:class => parts.GetValueOrDefault(typeof(T)) as T;
        public T AddComponent<T>() where T:class,new() {
            var part = new T();
            if (part is SyncInfoGameObjectTracker t) t.gameObject = this;
            parts.Add(typeof(T), part);
            return part;
        }
        public T GetOrAddComponent<T>() where T:class,new() => GetComponent<T>() ?? AddComponent<T>();
        public bool TryGetComponent<T>(out T part) where T:class => (part = GetComponent<T>()) != null;
    }
}
class WorldSnapshotRestored { public int networkKey; public string capturedResource, name = "root"; public bool mismatchLogged; }
class SyncInfoGameObjectTracker { public SyncInfo syncInfo; public int syncId; public GameObject gameObject; }
class Container {}
class Component {
    public GameObject gameObject;
    public GameObject transform => gameObject;
    public T GetComponentInParent<T>(bool inactive) where T:class => gameObject.GetComponent<T>();
}
class BuildingEntity : Component {
    public string id { get => gameObject.resource; set => gameObject.resource = value; }
}
class CeilingTurret : Component { public bool alwaysSee = true; }
static class SharedMain { public static bool WorldInSimRange(int position) => false; }
static class LayerBuildingStream {
    const string SlimTurretId = "ceilingturretslim";
    $register
    public static void Visit(CeilingTurret gun) => Register(gun, IsSlimTurret(gun) ? SlimTurretId : "ceilingturret");
}
class Item { public object affect; public GameObject transform = new("item"); }
static class Net { public static bool IsRunning = true, IsClient = true; public static bool IsServer => !IsClient; public static int ClientEntityManager => 1; }
static class Time { public static int frameCount = 100; }
static class NetObjectRegistry {
    public static Dictionary<int,SyncInfo> NetIdToSyncInfoDict = new();
    public static Dictionary<GameObject,SyncInfo> SyncRegistry = new();
    public static bool IsRegistered(GameObject g) => SyncRegistry.ContainsKey(g);
    public static bool IsRegistered(Component c) => IsRegistered(c.gameObject);
    public static void SafeNewGO(GameObject g) => throw new Exception("unexpected far registration");
}
static class SessionLog { public static string OneLine(string s) => s.Replace('\n',' '); }
static class SessionLogGame { public static List<string> lines = new(); public static void WorldSnapshot(string s) => lines.Add(s); }
static class ChunkSleep { public static void Drop(GameObject g) {} }
class WorldGeneration { public static WorldGeneration world = new(); public int biomeDepth = 11; }
static class EndingFlow { public static bool Active => true; }
record struct Vector2(int x) { public static float Distance(int a, Vector2 b) => Math.Abs(a-b.x); }
static class EndingLabObjects {
    public static List<GameObject> baked = new();
    static bool Keep(GameObject g) => g.critical;
    public static bool SceneCritical(GameObject g) => Keep(g);
    $bind
}
static class TrapClaim { public static bool GlassBlocked(int id) => false; }
static class Util {
    public static bool IsWorldGenerated() => true;
    public static bool IsWorldInstantiated() => true;
    public static bool IsGeneratingWorld() => false;
}
static class SavesystemPatch {
    public static byte[] SerializeWorldBlocks() => new byte[1];
    public static byte[] SerializeWorldFluids() => new byte[1];
}
static class WorldObjectSnapshot {
    public static List<GameObject> scene = new();
    public static byte[] Serialize() {
        foreach (var g in scene) WorldSnapshotTransfer.Key(g, g.resource);
        return new byte[1];
    }
}
class Field<T> { public T Value; }
class SyncInfo {
    static int nextId;
    public static GameObject slimSceneCopy;
    public int Id = ++nextId, Version = 1, creates, packets;
    public bool IsClient => Net.IsClient;
    public bool ItemUnavailable = false, IsDestroyed = false, objectWasSpawned, canSpawn = true;
    public int ClientManager => 1;
    public GameObject go;
    public SyncInfoGameObjectTracker tracker;
    public Field<int> checkpointKey = new(), container_data1 = new();
    public Field<string> resourceId = new();
    public SyncInfo(int key, string id) { checkpointKey.Value = key; resourceId.Value = id; }
    public static string GetItemID(GameObject o) => o.resource;
    void RebindMesh() {}
    bool CarryParentReady() => true;
    void ApplyLifepodPump(GameObject g) {}
    void ApplyPacketToObject(bool initial) { packets++; }
    int SpawnNearOwner() => 0;
    GameObject InstantiateResource(string id, int pos) {
        if (id == "ceilingturretslim") return slimSceneCopy;
        var lab = EndingLabObjects.Bind(id, new Vector2(pos));
        if (lab != null) return lab;
        if (!canSpawn) return null;
        creates++;
        var result = new GameObject(id);
        if (id == "newBox") result.AddComponent<Container>();
        return result;
    }
    public void WriteObjectIntoPacket() => WorldSnapshotTransfer.WriteKey(this);
    $create
}
public static class WorldSnapshotTransfer {
    static bool SnapshotMode = true, Applied = true, Applying, Failed, clientLoading, awaitingMode = false;
    static int nextKey = 60000, clientAbortFrame = -1;
    const int MaxBytes = 32 * 1024 * 1024;
    static byte[][] published;
    static bool failPreflight;
    static Dictionary<int,GameObject> clientObjects = new();
    static void Preflight(byte[][] parts) { if (failPreflight) throw new InvalidDataException(); }
    static void Fail(string reason) { Failed = true; clientAbortFrame = Time.frameCount; }
    $binding
    $guard
    static void Check(bool valid, string label) {
        if (!valid) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    static GameObject Saved(int key, string resource) {
        var g = new GameObject(resource);
        Track(g, key);
        return g;
    }
    public static void Run() {
        var box = Saved(42, "oldBox");
        var child = Saved(43, "tool");
        child.SetParent(box, true);
        var sync = new SyncInfo(42, "newBox");
        sync.canSpawn = false;
        Check(!sync.CreateObject() && !Failed && !box.destroyed && clientObjects[42] == box, "no prefab yet preserves the pending root");
        sync.canSpawn = true;
        Check(sync.CreateObject() && !Failed && sync.go.resource == "newBox" && sync.packets == 1 &&
            !box.active && box.destroyed && !clientObjects.ContainsKey(42) && sync.go.GetComponent<WorldSnapshotRestored>().networkKey == 42,
            "Applied mismatch instantiates LES once and retires the stale root");
        Check(sync.CreateObject() && sync.creates == 1 && SessionLogGame.lines.Count == 1 &&
            new[]{"key=42", "expected=newBox", "actual=oldBox", "entity=", "Applied=True", "Applying=False", "object=oldBox"}
                .All(SessionLogGame.lines[0].Contains), "retry neither duplicates nor floods diagnostics");
        var late = new SyncInfo(43, "");
        Check(!late.CreateObject() && clientObjects[43] == child && !child.destroyed && child.parent == sync.go, "independent child survives, empty resource waits");
        late.resourceId.Value = "tool";
        Check(late.CreateObject() && late.go == child && late.creates == 0 && !clientObjects.ContainsKey(43), "late match consumes exact child");
        var provisional = new SyncInfo(0, "device");
        provisional.CreateObject();
        var mesh = provisional.go;
        var saved = Saved(44, "device");
        provisional.checkpointKey.Value = 44;
        Check(provisional.CreateObject() && provisional.go == saved && mesh.destroyed && !NetObjectRegistry.IsRegistered(mesh), "late matching key replaces provisional replica");
        var already = new SyncInfo(0, "turret");
        already.CreateObject();
        var old = Saved(45, "oldTurret");
        already.checkpointKey.Value = 45;
        Check(already.CreateObject() && old.destroyed && already.creates == 1 && already.go.active, "late mismatch retains one authoritative replica");
        var critical = Saved(46, "scene");
        critical.critical = true;
        Check(new SyncInfo(46, "other").CreateObject() && !critical.destroyed, "preserve critical lab binding");
        var device = new GameObject("surgicalDevice") { critical = true };
        EndingLabObjects.baked.Add(device);
        var sceneRow = new SyncInfo(48, device.resource);
        var outdated = Saved(48, "oldDevice");
        Check(sceneRow.CreateObject() && sceneRow.go == device && sceneRow.creates == 0 && outdated.destroyed,
            "fallback binds the existing lab device without cloning it");
        Net.IsClient = false;
        var diskRoot = new GameObject("ceilingturret");
        Track(diskRoot, 1);
        var runtime = new GameObject("live");
        var row = new SyncInfo(0, "live") { go = runtime };
        NetObjectRegistry.SyncRegistry.Clear();
        NetObjectRegistry.SyncRegistry[runtime] = row;
        WorldObjectSnapshot.scene.AddRange(new[]{diskRoot, runtime});
        RefreshForLateJoin();
        int first = row.checkpointKey.Value;
        var lastGood = published;
        failPreflight = true;
        try { RefreshForLateJoin(); throw new Exception("preflight failure ignored"); }
        catch (InvalidDataException) { }
        failPreflight = false;
        Check(ReferenceEquals(lastGood, published) && !Failed, "failed late join preserves published state");
        try { Pack(new[] { new byte[MaxBytes] }); throw new Exception("oversized snapshot accepted"); }
        catch (InvalidDataException) { }
        var fresh = new GameObject("fresh");
        WorldObjectSnapshot.scene.Add(fresh);
        RefreshForLateJoin();
        Check(first == 60001 && row.checkpointKey.Value == first && Key(diskRoot, diskRoot.resource) == 1 && Key(fresh, "fresh") == 60002,
            "two refreshes preserve existing keys and allocate a fresh key");
        // Synthetic untagged variant. This exercises the ID rewrite, without assuming
        // that this particular prefab was in the report's unobserved server snapshot.
        diskRoot.AddComponent<BuildingEntity>().gameObject = diskRoot;
        LayerBuildingStream.Visit(new CeilingTurret { gameObject = diskRoot });
        var changed = new SyncInfo(0, SyncInfo.GetItemID(diskRoot)) { go = diskRoot };
        changed.WriteObjectIntoPacket();
        Check(changed.checkpointKey.Value == 1 && SessionLogGame.lines.Last().Contains("side=server key=1") &&
            SessionLogGame.lines.Last().Contains("expected=ceilingturretslim actual=ceilingturret"), "re-registration with changed resource diagnoses retained server key");
        Net.IsClient = true;
        var diskCopy = Saved(1, "ceilingturret");
        SyncInfo.slimSceneCopy = new GameObject("ceilingturretslim");
        var streamed = new SyncInfo(changed.checkpointKey.Value, changed.resourceId.Value);
        Check(streamed.CreateObject() && streamed.go == SyncInfo.slimSceneCopy && diskCopy.destroyed && !Failed,
            "previously distant root can be replaced after server re-registration");
        var remote = Saved(first, "live");
        Check(new SyncInfo(60002, "fresh").CreateObject() && clientObjects[first] == remote, "older client receives a fresh key without stealing a saved root");
        var remoteRow = new SyncInfo(first, "live");
        Check(remoteRow.CreateObject() && remoteRow.go == remote && remoteRow.creates == 0, "new join consumes the refreshed root");
        var conflict = new SyncInfo(47, "expected");
        Saved(47, "actual");
        Applied = false; Applying = true;
        Check(!conflict.CreateObject() && !Failed && clientObjects.ContainsKey(47), "application barrier blocks construct");
        Check(!TryAdopt(conflict, out _) && Failed && conflict.creates == 0, "Applying mismatch still rejects");
        Failed = Applying = false; Applied = clientLoading = true;
        Check(!conflict.CreateObject() && Failed && conflict.creates == 0, "ACK before load completion remains strict");
        Net.IsRunning = false;
        var item = new Item();
        Check(!Prefix(item), "failed shutdown frame guards missing LiquidAffect");
        item.affect = new object();
        Check(Prefix(item), "valid item still updates");
        item.affect = null; Time.frameCount++;
        Check(Prefix(item), "no guard leaked to offline play");
    }
}
"@
Add-Type -TypeDefinition $code
[WorldSnapshotTransfer]::Run()
