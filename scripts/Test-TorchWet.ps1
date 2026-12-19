# Compile the real Update postfix and server command with a liquid grid and a carried item.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"
$file = Join-Path $PSScriptRoot ../ScavPrototypeMP/SyncSystems/ItemSynchronizer.cs
$tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file))
$classes = $tree.GetRoot().DescendantNodes() | Where-Object { $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] }
$postfix = ($classes | Where-Object { $_.Identifier.Text -eq 'Item_Update_MultiplayerPatch' }).Members |
    Where-Object { $_.Identifier.Text -eq 'Postfix' }
$torch = ($classes | Where-Object { $_.Identifier.Text -eq 'TorchWet' }).Members |
    Where-Object { $_.Identifier.Text -in 'Init','InWetLiquid','HiddenInContainer' }
$methods = ($torch | ForEach-Object ToString) -join "`n"
$code = @"
using System;
using System.Collections.Generic;
using knetid = System.UInt16;
using Mathf = System.Math;
public static class TorchTest {
    class Container { public bool itemsVisible; }
    class SyncInfoGameObjectTracker { public bool isVisible = true; }
    class Item {
        public string id = "torch";
        public bool canGetWet = true;
        public float wetTime = -1000, condition = 1;
        public Container parent;
        public Item transform => this;
        public Item gameObject => this;
        public bool activeInHierarchy => true;
        public Vector2 position = new();
        public SyncInfoGameObjectTracker tracker = new();
        public bool TryGetComponent<T>(out T value) where T : class {
            value = tracker as T;
            return value != null;
        }
        public bool TryGetParentContainer(out Container box) => (box = parent) != null;
    }
    class Player { public Item body = new(); }
    class Vector2 {
        public float x = 0, y = 0;
        public static float Distance(Vector2 a, Vector2 b) => 0;
    }
    class WorldGeneration {
        public static WorldGeneration world = new();
        public int halfWidth = 50, halfHeight = 50;
        public Vector2 WorldToBlockPos(Vector2 p) => p;
    }
    class FluidManager {
        public static FluidManager main = new();
        public int liquid = 1;
        public bool HasLiquid(Vector2 p) => liquid > 0;
        public bool HasWetLiquid(Vector2 p) => liquid > 0 && liquid != 6;
    }
    static class Time { public static float time = 500; }
    static class Net { public static bool IsRunning = true; }
    static class BagSleep { public static void Note(Item item) {} }
    static class ChunkSleep { public static void Watch(Item item) {} }
    static class SimKeep { public static void ArmIfIdle(Item item) {} }
    class CustomItemBehaviour { public object[] data = null; }
    class SyncInfo {
        public Item item = new();
        public bool IsDestroyed => false;
        public void WriteObjectIntoPacket() {}
    }
    static class NetObjectRegistry {
        public static SyncInfo si = new();
        public static bool TryGetSyncInfo(ushort raw, out SyncInfo info) => (info = si) != null;
    }
    static class ServerMain {
        public static Dictionary<string, Action<Player,string,string[]>> ServerCustomCommandsDict = new();
    }
    class CTPostInitAttribute : Attribute {}
    static class TorchWet {
        static void Note(Item item) {}
        public static void Register() => Init();
        $methods
    }
    $postfix
    static void Check(bool result, string name) {
        if (!result) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    public static void Run() {
        TorchWet.Register();
        var item = NetObjectRegistry.si.item;
        item.parent = new Container();
        Postfix(item);
        Check(item.wetTime == -1000, "dry torch in hidden bag over wet liquid stays dry");
        item.wetTime = 480;
        Postfix(item);
        Check(item.wetTime == 480, "existing wet age retained without refresh");
        ServerMain.ServerCustomCommandsDict["torch_wet"](new Player(), "", new[] {"torch_wet", "1"});
        Check(item.wetTime == 480, "late nearby report cannot wet a stored torch");
        item.parent.itemsVisible = true;
        Postfix(item);
        Check(item.wetTime == 500, "visible container still exposes contents");
        item.parent = null;
        item.wetTime = -1000;
        FluidManager.main.liquid = 6;
        Postfix(item);
        Check(item.wetTime == -1000, "liquid 6 excluded by native HasWetLiquid");
        FluidManager.main.liquid = 1;
        item.tracker.isVisible = false;
        Postfix(item);
        Check(item.wetTime == -1000, "outside simulation visibility");
        item.tracker.isVisible = true;
        Postfix(item);
        Check(item.wetTime == 500, "exposed torch in wet liquid");
        item.id = "other";
        item.parent = new Container();
        FluidManager.main.liquid = 6;
        Time.time++;
        Postfix(item);
        Check(item.wetTime == 501, "unchanged non-torch path");
    }
}
"@
Add-Type -TypeDefinition $code
[TorchTest]::Run()
