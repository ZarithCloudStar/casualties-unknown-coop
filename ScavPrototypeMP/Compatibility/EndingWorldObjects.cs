#if FULLGAME
using CasualtiesTogetherUtils;
using HarmonyLib;
using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Together;

// BlueHeart lives under a DOSPAWN scene object, outside the item/building
// registry. Terrain and registered drill-pod entities still use world sync.
internal static class EndingWorldObjects {
    static GameObject clientScene;
    static int clientTravel = -1;
    static object clientSession;
    static CargoDrillPod hostPod;
    static float nextPodAudit;

    internal static bool Generate(Vector2 position, GameObject prefab) {
        if (!EndingFlow.Active || prefab == null || prefab.name != "BlueHeartCont") return true;
        if (Net.IsClient) return false;
        var state = EndingFlow.State;
        var world = WorldGeneration.world;
        // A midlevel checkpoint restores the saved terrain/pod but vanilla
        // GenerateEntityAtPos would still instantiate a newly randomized heart.
        // Keep the saved scene coordinates and let Apply rebuild the missing
        // heart after the snapshot barrier instead of overwriting them.
        if (world != null && WorldSnapshotTransfer.SnapshotMode && state.heartSceneReady &&
            state.heartSceneTravel == world.totalTraveled) {
            log.l($"[cargo-guard] keep saved BlueHeartCont origin={state.heartSceneX},{state.heartSceneY}; suppressed regenerated={position}");
            return false;
        }
        state.heartSceneReady = true;
        state.heartSceneTravel = world.totalTraveled;
        state.heartSceneX = position.x;
        state.heartSceneY = position.y;
        log.l($"[cargo] server BlueHeartCont origin={position} travel={state.heartSceneTravel}");
        return true;
    }

    internal static void Apply() {
        if (!EndingFlow.Active) return;
        var world = WorldGeneration.world;
        var state = EndingFlow.State;
        if (world == null || world.biomeDepth != 9 || world.generatingWorld || !Util.IsWorldGenerated() ||
            !state.heartSceneReady || state.heartSceneTravel != world.totalTraveled) return;
        // A client's native entity placement is suppressed before the checkpoint
        // terrain is restored. Never create cargo over the pre-snapshot terrain.
        if (WorldSnapshotTransfer.SnapshotMode && !WorldSnapshotTransfer.Applied) return;

        var prefab = Resources.Load<GameObject>("Structures/BlueHeartCont");
        if (prefab == null) return;
        Vector2 origin = new Vector2(state.heartSceneX, state.heartSceneY) - Vector2.one * .5f;

        if (Net.IsServer) {
            // The native finish normally creates both children. On a checkpoint
            // load Generate suppressed that path, so the saved heart is rebuilt
            // here after the snapshot and the pod is independently guarded.
            if (!(state.cargoTaken && !state.cargoAcquiring) && BlueHeart.main == null) {
                foreach (Transform child in prefab.transform) {
                    if (child.GetComponentInChildren<BlueHeart>(true) == null) continue;
                    var heartObject = Object.Instantiate(child.gameObject, origin + (Vector2)child.localPosition, child.localRotation);
                    log.l($"[cargo-guard] server rebuilt BlueHeart scene={heartObject.name} origin={origin} heart={BlueHeart.main?.transform.position} travel={state.heartSceneTravel}");
                    break;
                }
            }
            EnsureHostDrillPod(prefab, origin);
            return;
        }

        if (!Net.IsClient) return;
        if (!ReferenceEquals(clientSession, Net.ClientEntityManager) || (world != null && world.totalTraveled != clientTravel)) {
            if (clientScene != null) Object.Destroy(clientScene);
            clientScene = null;
            clientSession = Net.ClientEntityManager;
            clientTravel = world != null ? world.totalTraveled : -1;
        }
        if ((state.cargoTaken && !state.cargoAcquiring) || clientScene != null) return;
        foreach (Transform child in prefab.transform) {
            if (child.GetComponentInChildren<BlueHeart>(true) == null) continue;
            // Exactly the vanilla GenerateEntityAtPos offset (1705-1710).
            clientScene = Object.Instantiate(child.gameObject, origin + (Vector2)child.localPosition, child.localRotation);
            log.l($"[cargo] client BlueHeart scene={clientScene.name} origin={origin} heart={BlueHeart.main?.transform.position} travel={clientTravel}");
            break;
        }
    }

    // If a checkpoint omitted the pod (or a broken save removed it), recreate the
    // real prefab child at its original placement and register it for the peers.
    // The check is rate-limited: this runs from the per-frame EndingFlow tick.
    static void EnsureHostDrillPod(GameObject prefab, Vector2 origin) {
        if (!Net.IsServer || prefab == null) return;
        if (hostPod != null) return;
        if (Time.unscaledTime < nextPodAudit) return;
        nextPodAudit = Time.unscaledTime + 1f;
        foreach (var existing in Object.FindObjectsOfType<CargoDrillPod>(true)) {
            if (existing == null) continue;
            hostPod = existing;
            return;
        }
        foreach (Transform child in prefab.transform) {
            if (child.GetComponentInChildren<CargoDrillPod>(true) == null) continue;
            try {
                var podObject = Object.Instantiate(child.gameObject, origin + (Vector2)child.localPosition, child.localRotation);
                hostPod = podObject.GetComponentInChildren<CargoDrillPod>(true);
                var sync = NetObjectRegistry.Server_EnsureItemIsNetworkRegistered(podObject);
                if (sync != null) sync.WriteObjectIntoPacket();
                log.l($"[cargo-guard] server recreated CargoDrillPod at={podObject.transform.position} origin={origin} registered={sync != null}");
            } catch (Exception ex) {
                log.error($"[cargo-guard] could not recreate CargoDrillPod: {ex.Message}");
            }
            return;
        }
    }
}

[HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateEntityAtPos))]
internal static class Ending_AuthoritativeHeartScenePatch {
    [HarmonyPriority(Priority.First)]
    static bool Prefix(Vector2 pos, GameObject basObj) => EndingWorldObjects.Generate(pos, basObj);
}
#endif
