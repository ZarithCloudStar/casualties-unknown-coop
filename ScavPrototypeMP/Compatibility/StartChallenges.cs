#if FULLGAME
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Together;

internal readonly struct StartChallenges {
    static readonly int[] LimbRoots = { 3, 6, 9, 12 };

    readonly bool mindwiped, zeroskills, blind, amputee;
    internal bool Mindwiped => mindwiped;
    internal bool Any => mindwiped || zeroskills || blind || amputee;

    StartChallenges(Dictionary<string, object> settings) {
        bool Enabled(string key) => settings != null && settings.TryGetValue(key, out var value) && value is true;
        mindwiped = Enabled("mindwiped");
        zeroskills = Enabled("zeroskills");
        blind = Enabled("blind");
        amputee = Enabled("amputee");
    }

    static StartChallenges HostSettings() =>
        new StartChallenges(CasualtiesMultiplayerAPI.BattleRoyale.ResolveHostRunSettings(WorldMP.runSettings));

    static bool CanApply => Net.IsServer && WorldGeneration.world != null &&
        !DeferredPlayerSaveRestore.InProgress && !PlayerCheckpoint.RestoringBody;

    // The caller has already checked for a checkpoint or an in-memory rejoin.
    // A new player can enter at any depth, including a run loaded by the host.
    internal static void Initialize(Body body, ScavPlayer player = null) {
        if (!CanApply || body == null || body.skills == null) return;
        body.TryGetNetBody(out var netBody);
        if (player == null && netBody != null) player = netBody.plr;
        if (player != null && (player.startChallengesResolved || player.ServerPlayerState?.loaded_save == true ||
            player.checkpointRestoreFailed)) return;

        var settings = HostSettings();
        settings.Apply(body);
        if (player != null) {
            player.startChallengesResolved = true;
            if (netBody != null) MedicalSync.Server_QueueSendCharacterHealth(netBody, true);
        }
    }

    // loaded_save/resolved describe the original spawn. They must not exempt
    // a later death, but revival during world restoration must leave saves alone.
    internal static StartChallenges ForRevival(bool wasDead) =>
        wasDead && CanApply && !SaveSlots.LoadPrepared ? HostSettings() : default;

    internal void Apply(Body body) {
        if (mindwiped) {
            if (!body.TryGetComponent(out MindwipeScript wipe))
                wipe = body.gameObject.AddComponent<MindwipeScript>();
            body.mindWipe = wipe;
            wipe.active = true;
        }
        if (zeroskills) {
            body.skills.STR = body.skills.RES = 0;
            body.skills.expSTR = body.skills.expRES = 0f;
        }
        if (mindwiped || zeroskills) {
            body.skills.INT = 0;
            body.skills.expINT = 0f;
            body.skills.UpdateExpBoundaries();
        }
        if (blind) {
            body.eyeGone = body.bothEyesGone = true;
            var face = body.GetComponentInChildren<FacialExpression>();
            if (face != null) face.eyeTimeHealed = 500f;
        }
        if (amputee) {
            foreach (int root in LimbRoots)
                if (body.limbs != null && root < body.limbs.Length && body.limbs[root] != null &&
                    !body.limbs[root].prostheticInfo.hasProsthetic)
                    body.limbs[root].AttachProsthetic(Item.PegLimbInfo(), isLoad: true);
        }
    }
}

[HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.Start))]
static class WorldGeneration_StartChallenges_MultiplayerPatch {
    // For multiplayer, a single authority applies these four presets after it
    // knows which body is fresh. Clients receive skills, limbs and health via
    // the existing state sync, including when settings arrive after their body.
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        var vanilla = AccessTools.Method(typeof(WorldGeneration), nameof(WorldGeneration.GetRunSettingBool), new[] { typeof(string) });
        var gate = AccessTools.Method(typeof(WorldGeneration_StartChallenges_MultiplayerPatch), nameof(UseVanillaSetting));
        foreach (var instruction in instructions) {
            if (instruction.Calls(vanilla)) {
                instruction.opcode = OpCodes.Call;
                instruction.operand = gate;
            }
            yield return instruction;
        }
    }

    static bool UseVanillaSetting(string key) =>
        (!Net.IsRunning || (key != "mindwiped" && key != "zeroskills" && key != "blind" && key != "amputee")) &&
        WorldGeneration.GetRunSettingBool(key);

    static void Postfix(WorldGeneration __instance) {
        if (Net.IsServer && !SaveSystem.loadedRun && __instance.biomeDepth == 0 && PlayerCamera.main != null)
            StartChallenges.Initialize(PlayerCamera.main.body);
    }
}

#endif
