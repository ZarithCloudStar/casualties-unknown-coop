# Regression for zero-charge flashlight prediction and light-state validation.
# Compiles the real production methods against a tiny model, no game process.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.dll"
Add-Type -Path "$PSHOME/Microsoft.CodeAnalysis.CSharp.dll"

function Get-Members($file, $class, [string[]]$names) {
    $path = Join-Path $PSScriptRoot "../ScavPrototypeMP/$file.cs"
    $tree = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($path))
    $type = $tree.GetRoot().DescendantNodes() | Where-Object {
        $_ -is [Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax] -and $_.Identifier.Text -eq $class
    }
    $members = @($type.Members | Where-Object { $_.Identifier.Text -in $names })
    if ($members.Count -ne $names.Count) { throw "Missing or ambiguous members in $class" }
    ($members | ForEach-Object ToString) -join "`n"
}

$itemSync = Get-Members SyncSystems/ItemSynchronizer ItemSync @(
    'CustomItemBehaviourStateCanBeJustByte','LightPowered','TryGetLightState')
$combat = Get-Members SyncSystems/CombatStuff Body_UseItemInHand_MultiplayerPatch @(
    'HoldState','HeldState','HeldStateInfo','ForgetState','AnnouncePredictedUse')
$postfix = Get-Members SyncSystems/ItemSynchronizer CustomItemBehaviour_Update_MultiplayerPatch @('Postfix')
$serverUse = Get-Members SyncSystems/CombatStuff Body_UseItem_MultiplayerPatch @('Server_RequestUseItem')
$sendLight = Get-Members SyncSystems/CombatStuff Body_UseItem_MultiplayerPatch @('SendLightMode')

# Guard the call sites that decide whether a predicted/broadcast light is valid.
if ($postfix -notmatch 'HeldStateInfo\(' -or $postfix -notmatch '!authoritative && !ItemSync\.LightPowered\(item\)' -or $postfix -notmatch 'ForgetState\(lightSi\.syncId\)') {
    throw 'Postfix must only reject unpowered local prediction, not authoritative relay state'
}
if ($serverUse -notmatch 'ItemSync\.TryGetLightState\(si\.item, out byte validLightState\)') {
    throw 'Server request relay must validate the light charge'
}
if ($sendLight -notmatch 'ItemSync\.TryGetLightState\(si\.item, out byte validLightState\)') {
    throw 'Host light relay must validate the light charge'
}

$code = @"
using System;
using System.Collections.Generic;
using knetid = System.UInt16;
public class CustomItemBehaviour { public int state; }
public class BatteryItem { public bool hasCharge; }
public class Item {
    public string id = "";
    public BatteryItem battery;
    public float condition;
    public CustomItemBehaviour light;
    public bool TryGetComponent<T>(out T value) where T : class {
        value = light as T;
        return value != null;
    }
}
public class SyncInfo {
    public Item item;
    public void ArmPredictedUse() {}
}
public enum NetmsgId : byte { SERVER_RequestUseItem }
public static class Net { public static bool IsServer = false; }
public static class Time { public static float realtimeSinceStartup = 10f; }
public static class Multiplayer {
    public static int sent;
    public static void Client_SendSimpleMessageToServer(byte id, knetid itemId, knetid bodyNet, bool reliable) { sent++; }
}
public static class ItemSync {
    public static SyncInfo current;
    public static bool TryGetItemSyncInfo(knetid id, out SyncInfo info) { info = current; return info != null; }
    $itemSync
}
public static class Body_UseItemInHand_MultiplayerPatch {
    public struct StateHold { public byte state; public float until; public bool authoritative; }
    public static readonly Dictionary<ushort, StateHold> StateHolds = new();
    $combat
}
public static class Tests {
    static void Check(bool result, string name) {
        if (!result) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static Item Make(string id, bool powered, int state) {
        return new Item {
            id = id,
            battery = new BatteryItem { hasCharge = powered },
            condition = powered ? 1f : 0f,
            light = new CustomItemBehaviour { state = state }
        };
    }
    public static void Run() {
        var unpowered = Make("flashlight", false, 1);
        Check(!ItemSync.LightPowered(unpowered), "flashlight without charge is unpowered");
        Check(ItemSync.TryGetLightState(unpowered, out byte state) && state == 0,
            "unpowered flashlight validates to state 0, not transient 1");

        var powered = Make("flashlight", true, 2);
        Check(ItemSync.LightPowered(powered), "charged flashlight is powered");
        Check(ItemSync.TryGetLightState(powered, out state) && state == 2,
            "charged flashlight keeps its mode");

        var emergency = Make("emergencylight", false, 1);
        Check(ItemSync.TryGetLightState(emergency, out state) && state == 0,
            "empty emergency light validates to state 0");
        emergency.condition = 0.01f;
        Check(ItemSync.TryGetLightState(emergency, out state) && state == 1,
            "emergency light with positive condition keeps its mode");

        Check(!ItemSync.TryGetLightState(new Item { id = "scrapmetal" }, out _),
            "non-light items are not treated as lights");

        ItemSync.current = new SyncInfo { item = unpowered };
        Net.IsServer = false;
        Multiplayer.sent = 0;
        Body_UseItemInHand_MultiplayerPatch.StateHolds.Clear();
        Body_UseItemInHand_MultiplayerPatch.HoldState(11, 2);
        Body_UseItemInHand_MultiplayerPatch.AnnouncePredictedUse(11, 2);
        Check(Multiplayer.sent == 1, "unpowered click still asks host to authoritatively attempt the use");
        Check(!Body_UseItemInHand_MultiplayerPatch.HeldState(11, out byte held) || held == 0,
            "unpowered click does not preserve predicted nonzero light mode");
        Check(Time.realtimeSinceStartup > 0, "time stub available");

        powered.condition = 1f;
        ItemSync.current = new SyncInfo { item = powered };
        Body_UseItemInHand_MultiplayerPatch.AnnouncePredictedUse(11, 2);
        Check(Body_UseItemInHand_MultiplayerPatch.HeldState(11, out held) && held == 2,
            "powered click still preserves its immediate mode");

        Body_UseItemInHand_MultiplayerPatch.HoldState(12, 1, true);
        Check(Body_UseItemInHand_MultiplayerPatch.HeldStateInfo(12, out byte relayed, out bool authoritative) &&
            relayed == 1 && authoritative,
            "host-validated relay state is marked authoritative");
        Body_UseItemInHand_MultiplayerPatch.ForgetState(12);

        Body_UseItemInHand_MultiplayerPatch.ForgetState(11);
        Check(!Body_UseItemInHand_MultiplayerPatch.HeldState(11, out _),
            "stale held light can be cleared");
        Console.WriteLine("Flashlight prediction guards passed.");
    }
}
"@
Add-Type -TypeDefinition $code
[Tests]::Run()
