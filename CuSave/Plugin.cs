using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Bootstrap;
using CuSave.Contracts;
using CuSave.Runtime;
using HarmonyLib;
using UnityEngine;

namespace CuSave;

[BepInPlugin(Plugin.Id, "CuSave", "1.0.0")]
[BepInProcess("CasualtiesUnknown.exe")]
[BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("net.cucorelib", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin {
    public const string Id = "cuport.save";
    const string Coop = "CasualtiesMP";
    static Plugin owner;
    static SlotService solo;
    Harmony harmony;
    bool awaitingStart;

    void Awake() {
        if (owner != null || !Config.Bind("General", "Enabled", true, "Activate CuSave at startup. Restart to change.").Value)
            return;
        if (Application.version != "1.0.2" || WorldGeneration.world != null ||
            Environment.GetCommandLineArgs().Contains("--mp-dedicated") && !Chainloader.PluginInfos.ContainsKey(Coop)) {
            Logger.LogWarning("Unsupported version, running game or standalone dedicated process. No save hooks installed.");
            return;
        }
        owner = this;
        // Chainloader registers the Coop entry first for the declared soft dependency.
        // Start checks again before installing any standalone patches.
        awaitingStart = !BindCoop();
    }

    bool BindCoop() {
        if (!Chainloader.PluginInfos.TryGetValue(Coop, out var info)) return false;
        try {
            if (info.Instance is ICoopSaveHost host && SavePolicy.Compatible(host.ApiMajor, host.Capabilities) &&
                host.TryAttach(new SlotService(host, s => Logger.LogWarning(s)))) {
                Logger.LogInfo("Coop API v1. Storage and picker attached. No CuSave Harmony patches.");
            } else Logger.LogWarning("Incompatible or active Coop. Leaving its save hooks and files untouched.");
        } catch (Exception e) { Logger.LogError(e); }
        return true;
    }
    static bool HasConflictingHooks() {
        foreach (var method in new[] {
            AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.SaveGame)),
            AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.HasSave)),
            AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.TryLoadGame)),
            AccessTools.Method(typeof(WorldGeneration), nameof(WorldGeneration.SaveAndExit))
        }) {
            if (method == null || Harmony.GetPatchInfo(method)?.Owners.Any(id => id != CoreSaveBridge.Owner) == true) return true;
        }
        return false;
    }
    void Start() {
        if (!awaitingStart || owner != this) return;
        awaitingStart = false;
        if (BindCoop()) return;
        if (WorldGeneration.world != null || AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == Coop) ||
            Harmony.HasAnyPatches(Coop) || Harmony.HasAnyPatches(Id) || HasConflictingHooks()) {
            Logger.LogWarning("Another save owner is present. CuSave is inactive until restart.");
            return;
        }
        try {
            solo = new SlotService(null, s => Logger.LogWarning(s));
            harmony = new Harmony(Id);
            CoreSaveBridge.Install(harmony, () => solo.Single, () => false, () => false);
            foreach (var t in typeof(Plugin).Assembly.GetTypes().Where(t => t.IsDefined(typeof(HarmonyPatch), false)))
                harmony.PatchAll(t);
            if (PreRunScript.instance != null) solo.Single.RefreshPreview();
            Logger.LogInfo("Standalone CuSave 1.0.0 ready.");
        } catch (Exception e) {
            harmony?.UnpatchSelf();
            harmony = null; solo = null;
            Logger.LogError(e);
        }
    }
    void Update() { if (owner == this) solo?.Tick(); }
    void OnGUI() { if (owner == this) solo?.Picker.Draw(); }
    void OnDestroy() {
        if (owner != this) return;
        harmony?.UnpatchSelf();
        solo = null; owner = null;
    }

    static string ReadDirectory() => solo.Single.ReadPath;
    static string WriteDirectory() => solo.Single.WritePath;
    static IEnumerable<CodeInstruction> Route(IEnumerable<CodeInstruction> instructions, bool write, bool load) {
        var get = AccessTools.PropertyGetter(typeof(Application), nameof(Application.persistentDataPath));
        var delete = AccessTools.Method(typeof(File), nameof(File.Delete), new[] { typeof(string) });
        var handler = AccessTools.Method(typeof(Plugin), write ? nameof(WriteDirectory) : nameof(ReadDirectory));
        int paths = 0;
        foreach (var code in instructions) {
            if (code.Calls(get)) { code.operand = handler; paths++; }
            if (load && code.Calls(delete)) { code.opcode = OpCodes.Pop; code.operand = null; }
            yield return code;
        }
        if ((write || load) && paths == 0) throw new InvalidOperationException("Unsupported save path IL.");
    }

    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.HasSave))]
    static class HasSave {
        static bool Prefix(ref bool __result) {
            __result = solo.Single.HasSave;
            return false;
        }
    }
    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.SaveGame))]
    static class Save {
        static bool Prefix(bool __runOriginal) => __runOriginal && solo.Single.BeforeSaveGame();
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            Route(instructions, true, false);
    }
    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.SaveAndExit))]
    static class Exit {
        static bool Prefix(bool __runOriginal) => __runOriginal && solo.Single.BeforeExit();
    }
    [HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.LoadRun))]
    static class LoadRun {
        static bool Prefix(bool __runOriginal) => __runOriginal && solo.Single.BeforeLoadRun();
    }
    [HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.StartRun))]
    static class NewRun {
        static bool Prefix(bool __runOriginal) {
            if (!__runOriginal || solo.Picker.IsOpen || solo.Single.LoadPrepared || solo.Single.Writing) return false;
            solo.Single.NewRun();
            return true;
        }
    }
    [HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.Start))]
    static class Menu {
        static void Prefix() { solo.Single.MenuStarted(); modifierWorld = null; }
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            Route(instructions, false, false);
        static void Postfix() => solo.Single.RefreshPreview();
    }
    [HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.HandleInput))]
    static class InputBlock {
        static bool Prefix() => !solo.Picker.IsOpen;
    }
    static WorldGeneration modifierWorld;
    static int modifier;
    static float? gravity;
    [HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.TryLoadGame))]
    static class Load {
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            Route(instructions, false, true);
        static bool Prefix() {
            if (!solo.Context().Preserve) return true;
            SaveSystem.loadedRun = false;
            return false;
        }
        static void Postfix(bool __runOriginal) {
            if (!__runOriginal || !SaveSystem.loadedRun || WorldGeneration.world == null) return;
            modifierWorld = null;
            try {
                var root = SinglePlayer.ValidateFile(Path.Combine(ReadDirectory(), "save.sv"));
                if (root["MODIFIER"] == null) return;
                modifier = (int)root["MODIFIER"];
                gravity = (float?)root["MODIFIER_GRAVITY"];
                if (modifier == -1 || (modifier >= 0 && modifier < LayerModifier.availableModifiers.Length &&
                    LayerModifier.availableModifiers[modifier] != null)) modifierWorld = WorldGeneration.world;
            } catch (Exception e) { owner.Logger.LogWarning(e); }
        }
    }
    [HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.ApplyLayerModifiers))]
    static class Modifiers {
        static bool Prefix(WorldGeneration __instance) {
            if (!ReferenceEquals(__instance, modifierWorld)) return true;
            modifierWorld = null;
            if (modifier < 0) return false;
            var mod = LayerModifier.availableModifiers[modifier];
            if (mod is TurbulentModifier && gravity is float y && y >= -55 && y <= -30)
                Physics2D.gravity = new Vector2(0, y);
            else mod.Initialize(__instance);
            mod.active = true;
            __instance.layerPrefix = Locale.GetOther("layermodifier" + modifier);
            __instance.layerDescription = Locale.GetOther("layermodifier" + modifier + "dsc");
            return false;
        }
    }
    [HarmonyPatch(typeof(ConsoleScript), nameof(ConsoleScript.RegisterAllCommands))]
    static class ConsoleExit {
        static void Postfix() {
            var cmd = ConsoleScript.SearchExact("saveandquit");
            if (cmd == null) return;
            var original = cmd.action;
            cmd.action = args => {
                if (solo == null || WorldGeneration.world == null) { original(args); return; }
                if (solo.Context().Preserve) return;
                if (WorldGeneration.world.biomeDepth >= 9)
                    throw new InvalidOperationException("Saving unavailable on this layer.");
                if (ConsoleScript.instance != null && ConsoleScript.instance.active) ConsoleScript.instance.ToggleActiveState();
                solo.Single.SaveCurrentLayer();
            };
        }
    }
}
