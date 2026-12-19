# Regression for the cargo-layer checkpoint/heart/drill-pod guards.
# Compiles the real EndingWorldObjects methods against a small scene model.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
$parse = [Microsoft.CodeAnalysis.CSharp.CSharpParseOptions]::Default.WithPreprocessorSymbols([string[]]@('FULLGAME'))

function Get-Members($file, $class, [string[]]$names) {
    $path = Join-Path $PSScriptRoot "../ScavPrototypeMP/$file.cs"
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path), $parse)
    $type = $tree.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] -and $_.Identifier.Text -eq $class
    }
    $members = @($type.Members | Where-Object { $_.Identifier.Text -in $names })
    if ($members.Count -ne $names.Count) { throw "Missing or ambiguous members in $class" }
    ($members | ForEach-Object ToString) -join "`n"
}

$worldObjects = Get-Members Compatibility/EndingWorldObjects EndingWorldObjects @(
    'Generate','Apply','EnsureHostDrillPod')

$code = @"
#define FULLGAME
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
using knetid = System.UInt16;
public struct Vector2 {
    public float x, y;
    public Vector2(float x, float y) { this.x = x; this.y = y; }
    public static Vector2 one => new(1f, 1f);
    public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.x + b.x, a.y + b.y);
    public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.x - b.x, a.y - b.y);
    public static Vector2 operator *(Vector2 a, float b) => new(a.x * b, a.y * b);
    public override string ToString() => x + "," + y;
}
namespace UnityEngine {
    public struct Quaternion {}
    public class GameObject {
        public string name;
        public bool blueHeart, cargoPod;
        public Transform transform;
        public GameObject(string name) { this.name = name; transform = new Transform(this); }
        public T GetComponentInChildren<T>(bool includeInactive) where T : class, new() =>
            transform.GetComponentInChildren<T>(includeInactive);
    }
    public class Transform : IEnumerable<Transform> {
        public GameObject gameObject;
        public Vector2 localPosition, position;
        public Quaternion localRotation;
        public bool blueHeart, cargoPod;
        public readonly List<Transform> children = new();
        public Transform(GameObject go) { gameObject = go; }
        public T GetComponentInChildren<T>(bool includeInactive) where T : class, new() {
            if (typeof(T) == typeof(BlueHeart) && blueHeart) return new T();
            if (typeof(T) == typeof(CargoDrillPod) && cargoPod) return new T();
            foreach (var child in children) {
                var found = child.GetComponentInChildren<T>(includeInactive);
                if (found != null) return found;
            }
            return null;
        }
        public IEnumerator<Transform> GetEnumerator() => children.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => children.GetEnumerator();
    }
    public static class Object {
        public static int createdHearts;
        public static List<CargoDrillPod> pods = new();
        public static GameObject Instantiate(GameObject original, Vector2 position, Quaternion rotation) {
            var copy = new GameObject(original.name) { blueHeart = original.blueHeart, cargoPod = original.cargoPod };
            copy.transform.position = position;
            if (original.blueHeart) {
                createdHearts++;
                BlueHeart.main = new BlueHeart { transform = copy.transform };
            }
            if (original.cargoPod) pods.Add(new CargoDrillPod());
            return copy;
        }
        public static void Destroy(GameObject go) {}
        public static T[] FindObjectsOfType<T>(bool includeInactive) where T : class, new() {
            if (typeof(T) == typeof(CargoDrillPod)) {
                var found = new List<T>();
                foreach (var pod in pods) found.Add((T)(object)pod);
                return found.ToArray();
            }
            return Array.Empty<T>();
        }
    }
    public static class Resources {
        public static GameObject Prefab;
        public static T Load<T>(string path) where T : class => Prefab as T;
    }
    public static class Time { public static float unscaledTime = 1f; }
}
public class BlueHeart {
    public static BlueHeart main;
    public Transform transform;
}
public class CargoDrillPod {}
public class SyncInfo { public void WriteObjectIntoPacket() {} }
public static class NetObjectRegistry {
    public static int registered;
    public static SyncInfo Server_EnsureItemIsNetworkRegistered(GameObject go) { registered++; return new SyncInfo(); }
}
public static class Net {
    public static bool IsServer = true, IsClient = false;
    public static int ClientEntityManager = 1;
}
public class EndingSaveData {
    public bool heartSceneReady, cargoTaken, cargoAcquiring;
    public int heartSceneTravel;
    public float heartSceneX, heartSceneY;
}
public static class EndingFlow {
    public static bool Active = true;
    public static EndingSaveData State = new();
}
public class WorldGeneration {
    public static WorldGeneration world = new();
    public int biomeDepth = 9, totalTraveled = 100;
    public bool generatingWorld;
}
public static class WorldSnapshotTransfer {
    public static bool SnapshotMode = true, Applied = false;
}
public static class Util { public static bool IsWorldGenerated() => true; }
public static class log {
    public static void l(string message) {}
    public static void error(string message) {}
}
public static class EndingWorldObjects {
    static GameObject clientScene;
    static int clientTravel = -1;
    static object clientSession;
    static CargoDrillPod hostPod;
    static float nextPodAudit;
    $worldObjects
}
public static class Tests {
    static void Check(bool result, string name) {
        if (!result) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static Transform Child(GameObject prefab, string name, bool heart, bool pod, Vector2 local) {
        var child = new GameObject(name) { blueHeart = heart, cargoPod = pod };
        child.transform.blueHeart = heart;
        child.transform.cargoPod = pod;
        child.transform.localPosition = local;
        prefab.transform.children.Add(child.transform);
        return child.transform;
    }
    public static void Run() {
        var prefab = new GameObject("BlueHeartCont");
        Child(prefab, "DOSPAWN", true, false, new Vector2(0f, 0f));
        Child(prefab, "highpowereddrillpod", false, true, new Vector2(0f, 5f));
        Resources.Prefab = prefab;

        EndingFlow.Active = true;
        EndingFlow.State = new EndingSaveData { heartSceneReady = true, heartSceneTravel = 100, heartSceneX = 10f, heartSceneY = 20f };
        WorldGeneration.world = new WorldGeneration { biomeDepth = 9, totalTraveled = 100 };
        WorldSnapshotTransfer.SnapshotMode = true;
        WorldSnapshotTransfer.Applied = false;
        Net.IsServer = true; Net.IsClient = false;
        BlueHeart.main = null;

        Check(!EndingWorldObjects.Generate(new Vector2(99f, 99f), prefab), "host checkpoint suppresses regenerated heart");
        Check(EndingFlow.State.heartSceneX == 10f && EndingFlow.State.heartSceneY == 20f, "saved cargo origin is preserved across regeneration");

        EndingWorldObjects.Apply();
        Check(BlueHeart.main == null && UnityEngine.Object.createdHearts == 0 && UnityEngine.Object.pods.Count == 0,
            "host waits for checkpoint snapshot before rebuilding cargo");

        WorldSnapshotTransfer.Applied = true;
        EndingWorldObjects.Apply();
        Check(UnityEngine.Object.createdHearts == 1 && BlueHeart.main != null, "host rebuilds the saved heart after the snapshot");
        Check(EndingFlow.State.heartSceneX == 10f && EndingFlow.State.heartSceneY == 20f, "host rebuild keeps saved cargo coordinates");
        Check(UnityEngine.Object.pods.Count == 1 && NetObjectRegistry.registered == 1,
            "host recreates and registers a missing drill pod after restore");

        EndingWorldObjects.Apply();
        Check(UnityEngine.Object.createdHearts == 1 && UnityEngine.Object.pods.Count == 1,
            "host cargo/pod guard does not duplicate objects every frame");

        // A normal fresh generation must still record the generated origin.
        WorldSnapshotTransfer.SnapshotMode = false;
        EndingFlow.State.heartSceneReady = false;
        Check(EndingWorldObjects.Generate(new Vector2(33f, 44f), prefab), "normal generation does not suppress the heart");
        Check(EndingFlow.State.heartSceneReady && EndingFlow.State.heartSceneX == 33f && EndingFlow.State.heartSceneY == 44f,
            "normal generation records the new origin");

        // Clients cannot use the server origin-save path and must not overwrite it.
        Net.IsServer = false; Net.IsClient = true;
        WorldSnapshotTransfer.SnapshotMode = true;
        WorldSnapshotTransfer.Applied = false;
        Check(!EndingWorldObjects.Generate(new Vector2(55f, 66f), prefab), "client suppresses native heart generation");
        Check(EndingFlow.State.heartSceneX == 33f && EndingFlow.State.heartSceneY == 44f, "client generation cannot overwrite the host origin");
        int clientHeartsBefore = UnityEngine.Object.createdHearts;
        EndingWorldObjects.Apply();
        Check(UnityEngine.Object.createdHearts == clientHeartsBefore, "client waits for snapshot before creating cargo");
        WorldSnapshotTransfer.Applied = true;
        EndingWorldObjects.Apply();
        Check(UnityEngine.Object.createdHearts == clientHeartsBefore + 1, "client creates cargo after snapshot apply");

        Console.WriteLine("Cargo checkpoint guards passed.");
    }
}
"@
Add-Type -TypeDefinition $code
[Tests]::Run()
