#if FULLGAME
using HarmonyLib;
using System.Collections.Generic;
using System.Reflection.Emit;

namespace Together;

// SelfDestructSequence acts on PlayerCamera.body, which during spectating is
// the watched player's body. The normal (chipped) quit path calls
// StartSelfDestruct directly, not through PauseGiveUp.GiveUp.
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.StartSelfDestruct))]
internal static class PlayerCamera_SelfDestructSpectatorGuard {
    static bool Prefix(PlayerCamera __instance) {
        if (!Net.IsRunning) return true;
        if (UIInGame.SpectatorModeActive) UIInGame.StopSpectatorMode();
        Body localBody = ScavPlayer.LocalPlayer?.body;
        if (localBody == null || __instance.body != localBody) {
            log.warn($"[selfdestruct] refused: camera body {__instance.body?.name ?? "null"} is not local");
            return false;
        }
        return true;
    }
}

// Keep vanilla's four confirmation clicks, but never leave the room here.
[HarmonyPatch(typeof(PauseHandler), nameof(PauseHandler.TryQuit))]
internal static class PauseGiveUp {
    static bool QuitDirectly() => WorldGeneration.unchipped && (!Net.IsRunning || Net.IsServer);

    static bool SandboxHostExit(PlayerCamera camera) {
        // Sandbox runs in the tutorial world. Vanilla's tutorial branch is a
        // one-click exit, but the old transpiler sent it through GiveUp and
        // started self-destruct instead. The host must go straight to the menu.
        if (!Net.IsServer || WorldGeneration.world == null) return false;
        if (WorldGeneration.world.biomeOverride != WorldGeneration.OverrideSceneType.Tutorial &&
            !WorldGeneration.unchipped) return false;
        camera.ToMainMenu();
        return true;
    }

    static void GiveUp(PlayerCamera camera) {
        if (!Net.IsRunning) { camera.ToMainMenu(); return; }
        if (SandboxHostExit(camera)) return;
        if (ScavPlayer.LocalPlayer?.IsAlive() != true || camera.selfDestructActive) return;
        Body localBody = ScavPlayer.LocalPlayer?.body;
        if (localBody == null) return;
        // SelfDestructSequence operates on PlayerCamera.body. While dead or
        // unconscious and spectating, that is someone else's body.
        if (UIInGame.SpectatorModeActive) UIInGame.StopSpectatorMode();
        if (camera.body != localBody) {
            log.warn($"[selfdestruct] refused: camera body {camera.body?.name ?? "null"} is not local {localBody.name}");
            return;
        }
        if (PauseHandler.paused) PauseHandler.TogglePause();
        camera.StartSelfDestruct();
    }

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        foreach (var code in instructions) {
            if (code.Calls(AccessTools.PropertyGetter(typeof(WorldGeneration), nameof(WorldGeneration.unchipped)))) {
                code.opcode = OpCodes.Call;
                code.operand = AccessTools.Method(typeof(PauseGiveUp), nameof(QuitDirectly));
            } else if (code.Calls(AccessTools.Method(typeof(PlayerCamera), nameof(PlayerCamera.ToMainMenu)))) {
                code.opcode = OpCodes.Call;
                code.operand = AccessTools.Method(typeof(PauseGiveUp), nameof(GiveUp));
            }
            yield return code;
        }
    }
}
#endif
