#if DIAG_SELFDESTRUCT
using HarmonyLib;
using UnityEngine;

namespace Together;

// Diagnostic-only build. This file must not change gameplay behavior.
internal static class SelfDestructDiagnostics {
    static double startedAt = -1;
    static double nextSample;
    static int lastFrame = -1;
    static double lastFrameAt;
    static bool lastHold;
    static bool lastDeadScreen;

    internal static void Start() {
        startedAt = Time.realtimeSinceStartupAsDouble;
        nextSample = 0;
        lastFrame = Time.frameCount;
        lastFrameAt = startedAt;
        lastHold = false;
        lastDeadScreen = false;
        log.l("[diag-selfdestruct] START " + Snapshot());
    }

    internal static void Tick() {
        if (startedAt < 0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        float elapsed = (float)(now - startedAt);
        if (Time.frameCount != lastFrame + 1) {
            double gap = now - lastFrameAt;
            if (gap > 0.75) log.warn($"[diag-hang] frame_gap={gap:F2}s frames={Time.frameCount - lastFrame} elapsed={elapsed:F2}s {Snapshot()}");
        }
        lastFrame = Time.frameCount;
        lastFrameAt = now;

        var cam = PlayerCamera.main;
        bool hold = LoadReconnect.HoldClientSimulation || SteamLobbyRecovery.Waiting;
        bool dead = cam != null && cam.didDeathScreen;
        if (hold != lastHold) {
            lastHold = hold;
            log.l($"[diag-hold] loadHold={LoadReconnect.HoldClientSimulation} lobbyWait={SteamLobbyRecovery.Waiting} timeScale={Time.timeScale:F2} {Snapshot()}");
        }
        if (dead != lastDeadScreen) {
            lastDeadScreen = dead;
            log.l($"[diag-deathscreen] active={dead} {Snapshot()}");
        }

        // Keep sampling after the sequence ends so a stuck ECG/end screen is visible.
        if (elapsed <= 25f && now >= nextSample) {
            nextSample = now + 0.5;
            log.l($"[diag-selfdestruct] t={elapsed:F2} {Snapshot()}");
        }
        if (elapsed > 25f) startedAt = -1;
    }

    static string Snapshot() {
        var cam = PlayerCamera.main;
        var body = ScavPlayer.LocalPlayer?.body;
        var world = WorldGeneration.world;
        float brain = body != null ? body.brainHealth : -1;
        float consciousness = body != null ? body.consciousness : -1;
        bool alive = body != null && body.alive;
        string bodyState = body == null ? "body=null" :
            $"alive={alive} brain={brain:F1} conscious={consciousness:F1} forceNoMove={body.forceNoMovement} forceWalk={body.forceWalk}";
        string camState = cam == null ? "cam=null" :
            $"selfDestruct={cam.selfDestructActive} deadScreen={cam.didDeathScreen} black={cam.blackAmount:F2} " +
            $"endScreen={cam.endScreen != null && cam.endScreen.gameObject.activeSelf} " +
            $"ecg={cam.consciousnessECG != null && cam.consciousnessECG.active} " +
            $"camBodyLocal={body != null && cam.body == body}";
        string worldState = world == null ? "world=null" :
            $"cutscene={world.cutsceneActive} depth={world.biomeDepth}";
        return $"net={Net.IsRunning}/{Net.Type} ts={Time.timeScale:F2} pause={PauseHandler.paused} " +
            $"loadHold={LoadReconnect.HoldClientSimulation} lobbyWait={SteamLobbyRecovery.Waiting} " +
            $"spectator={UIInGame.SpectatorModeActive} {bodyState} {camState} {worldState}";
    }
}

[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.StartSelfDestruct))]
internal static class DiagSelfDestructStart {
    static void Postfix() => SelfDestructDiagnostics.Start();
}

[HarmonyPatch(typeof(PlayerCamera), "HandleDeathScreen")]
internal static class DiagDeathScreen {
    [HarmonyPriority(Priority.First)]
    static void Prefix(PlayerCamera __instance) =>
        log.l($"[diag-deathscreen] PRE active={__instance.didDeathScreen} black={__instance.blackAmount:F2} alive={ScavPlayer.LocalPlayer?.body?.alive}");

    [HarmonyPriority(Priority.Last)]
    static void Postfix(PlayerCamera __instance) =>
        log.l($"[diag-deathscreen] POST active={__instance.didDeathScreen} black={__instance.blackAmount:F2} alive={ScavPlayer.LocalPlayer?.body?.alive}");
}

[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.SetTimeScale))]
internal static class DiagTimeScale {
    static void Postfix(PlayerCamera.SpeedType speed, bool force) =>
        log.l($"[diag-timescale] requested={speed} force={force} timeScale={Time.timeScale:F2} selfDestruct={PlayerCamera.main?.selfDestructActive} deadScreen={PlayerCamera.main?.didDeathScreen}");
}
#endif
