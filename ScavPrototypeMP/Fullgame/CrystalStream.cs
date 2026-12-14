#if FULLGAME
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Together;

// The generic object sync registers at most 16 objects per pass. Crystal
// biomes are dense, so clients see the terrain first and crystals pop in over
// several seconds. Preload only crystals that are already near a remote client;
// spend at most 2ms/frame and let the normal stream pick up everything else.
internal static class CrystalStream {
    const float Radius = 160f;
    const float ScanInterval = 1f;
    const int MaxPerFrame = 8;
    const int MaxCandidatesPerFrame = 128;
    const long BudgetMs = 2;

    struct Candidate {
        internal CrystalBehaviour crystal;
        internal BuildingEntity build;
    }

    static readonly List<Candidate> Candidates = new();
    static readonly Queue<BuildingEntity> Queue = new();
    static readonly HashSet<BuildingEntity> Queued = new();
    static readonly List<Vector2> RemotePositions = new();
    static readonly Stopwatch Watch = new();
    static float nextScan, nextLog;
    static int cursor, loaded, lastLoaded;

    internal static void Tick() {
        if (!Net.IsRunning || !Net.IsServer || !SharedMain.LocalWorldIsGenerated) return;
        float now = Time.unscaledTime;
        CollectRemotePositions();
        if (RemotePositions.Count == 0) return;

        Watch.Restart();
        // Never rebuild the whole candidate list while an incomplete scan is
        // still being consumed. This turns the old per-frame full-list walk into
        // an incremental pass with a hard candidate budget.
        if (now >= nextScan && cursor >= Candidates.Count) {
            Candidates.Clear();
            foreach (CrystalBehaviour crystal in Object.FindObjectsOfType<CrystalBehaviour>(true)) {
                if (crystal == null) continue;
                BuildingEntity build = crystal.GetComponentInParent<BuildingEntity>(true);
                if (build != null) Candidates.Add(new Candidate { crystal = crystal, build = build });
            }
            cursor = 0;
            nextScan = now + ScanInterval;
        }

        int checkedThisFrame = 0;
        while (cursor < Candidates.Count && checkedThisFrame < MaxCandidatesPerFrame && Watch.ElapsedMilliseconds < BudgetMs) {
            Candidate candidate = Candidates[cursor++];
            checkedThisFrame++;
            if (candidate.crystal == null || candidate.build == null) continue;
            if (NetObjectRegistry.IsRegistered(candidate.build)) continue;
            Vector2 pos = candidate.build.transform.position;
            if (!Eligible(pos)) continue;
            if (Queued.Add(candidate.build)) Queue.Enqueue(candidate.build);
        }

        int processed = 0;
        while (Queue.Count > 0 && processed < MaxPerFrame && Watch.ElapsedMilliseconds < BudgetMs) {
            BuildingEntity build = Queue.Dequeue();
            if (build == null) continue;
            Queued.Remove(build);
            if (NetObjectRegistry.IsRegistered(build) || !Eligible(build.transform.position)) continue;
            try {
                NetObjectRegistry.SafeNewGO(build.gameObject);
                loaded++;
            } catch (System.Exception ex) {
                log.warn("[crystal-stream] register failed: " + ex.Message);
            }
            processed++;
        }

        if (now >= nextLog) {
            nextLog = now + 5f;
            if (loaded != lastLoaded)
                log.l($"[crystal-stream] preloaded={loaded - lastLoaded} queued={Queue.Count}");
            lastLoaded = loaded;
        }
    }

    static void CollectRemotePositions() {
        RemotePositions.Clear();
        foreach (ScavPlayer plr in ScavPlayer.ClientIdToPlayerDict.Values) {
            if (plr == null || plr.IsLocal || plr.body == null) continue;
            RemotePositions.Add(plr.ServerPlayerState?.last_client_position ?? plr.pos);
        }
    }

    // Keep the preload window and the generic object retention window aligned.
    // Otherwise a crystal can be registered, released as far away, and then
    // immediately preloaded again in a loop.
    static bool Eligible(Vector2 pos) {
        if (!SharedMain.WorldInSimRange(pos)) return false;
        foreach (Vector2 at in RemotePositions) {
            if (Vector2.Distance(pos, at) <= Radius) return true;
        }
        return false;
    }
}
#endif
