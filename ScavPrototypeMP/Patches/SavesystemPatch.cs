using HarmonyLib;
using CasualtiesTogetherUtils;
using KrokV5Optimization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using UnityEngine;

namespace Together;



// Includes calls from the native multiplayer loader. Preserve the game's
// ASCII default and BOM detection after bounding the expanded bytes.
[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.Unzip))]
internal static class BoundedSaveReader {
    static bool Prefix(byte[] __0, ref string __result) {
        using var stream = new MemoryStream(Util.Decompress(__0), false);
        using var reader = new StreamReader(stream, System.Text.Encoding.ASCII);
        __result = reader.ReadToEnd();
        return false;
    }
}

[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.HasSave))]
public static class SaveSystem_HasSave_MultiplayerPatch {



    internal static bool force = false;
    private static bool Prefix(ref bool __result) {
        if (!Net.IsRunning && !DedicatedServer.Active) return true;
        if (force) {
            __result = true;
            force = false;
            return false;
        }
        if (DedicatedServer.Active) {
            __result = false; // Dedicated operator chooses the save slot explicitly.
            return false;
        }

        // vanilla path is the save.sv the menu reads, so only that file counts.
        string path = SavesystemPatch.GetTheOnePersistentDataPathWithSaveFile();
        SavesystemPatch.savedatapathreplacement = path;
        #if FULLGAME
        __result = SavesystemPatch.HasMultiplayerSaveFile();
#else
        if (path == SavesystemPatch.vanillasavefolder) {
            __result = SavesystemPatch.HasVanillaSaveFile();
        } else {
            __result = SavesystemPatch.HasAnySaveFile();
        }
#endif
        return false;
    }
}










[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.SaveGame))]
public static class SaveSystem_SaveGame_MultiplayerPatch {
    public static WorldGeneration world => WorldGeneration.world;
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        foreach (var instruction in instructions) {
            if (instruction.Calls(AccessTools.Method(typeof(File), nameof(File.WriteAllBytes), new[] { typeof(string), typeof(byte[]) })))
                instruction.operand = AccessTools.Method(typeof(SaveSystem_SaveGame_MultiplayerPatch), nameof(WriteBody));
            yield return instruction;
        }
    }
    internal static void CheckTarget(string folder) {
        if (!Net.LiveServer || string.IsNullOrWhiteSpace(folder))
            throw new InvalidOperationException("Missing live server checkpoint target.");
        string root = Path.GetFullPath(SavesystemPatch.mpsavefolder).TrimEnd(Path.DirectorySeparatorChar);
        string target = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
        if (!string.Equals(Path.GetDirectoryName(target), root, StringComparison.Ordinal))
            throw new IOException("Checkpoint must be a player directory in the current multiplayer save.");
    }

    static void WriteBody(string official, byte[] bytes) {
        if (!force && !Net.IsRunning) {
            File.WriteAllBytes(official, bytes);
            return;
        }
        string folder = SavesystemPatch.savedatapathreplacement;
        if (force) {
            CheckTarget(folder);
            if (folder != forcedFolder || forcedBytes != null)
                throw new IOException("Checkpoint target changed or duplicate native write.");
            forcedBytes = bytes;
        } else {
            if (!Net.LiveServer || folder != SavesystemPatch.mpsavefolder)
                throw new IOException("Missing multiplayer root save target.");
            PlayerCheckpoint.CommitBody(folder, bytes, PlayerCamera.main.body, null);
        }
    }
    static string forcedFolder;
    static byte[] forcedBytes;
    static bool force = false;
    static bool wrote;
    internal static bool NativeWriter => wrote;
    // Host transfer snapshots the live _session, not the active slot. The slot
    // save path (SaveSlots.SaveVanilla) commits a slot generation instead of
    // refreshing _session/STEAM_*/save.sv, so the fresh-save check fails.
    internal static bool CapturingCheckpoint;

    // checkpoint writes one body into a folder that is already selected. the wipe prefix must not run.
    internal static byte[] WriteForced(Body body) {
        CheckTarget(SavesystemPatch.savedatapathreplacement);
        if (force || body == null || PlayerCamera.main == null)
            throw new InvalidOperationException("Invalid or nested player checkpoint.");
        var camera = PlayerCamera.main;
        Body previous = camera != null ? camera.body : null;
        force = true;
        forcedFolder = SavesystemPatch.savedatapathreplacement;
        try {
            camera.body = body;
            SaveSystem.SaveGame();
            CheckTarget(forcedFolder);
            return forcedBytes ?? throw new IOException("Native writer did not produce a player checkpoint.");
        } finally {
            forcedFolder = null;
            forcedBytes = null;
            force = false;
            if (camera != null)
                camera.body = previous;
        }
    }

    static bool Prefix() {
        wrote = false;
        if (!Net.IsRunning && !DedicatedServer.Active) return true;
#if FULLGAME
        if (DedicatedServer.Active && !force) {
            if (Net.IsDedicatedServer && !SavesystemPatch.PreserveSave)
                DedicatedServer.SaveCheckpoint();
            return false;
        }
        if (!force && Net.IsRunning && Net.IsClient) return false;
        if (!force && !CapturingCheckpoint && SaveSlots.Enabled && Net.IsRunning && Net.IsServer && !SavesystemPatch.PreserveSave) {
            try { SaveSlots.SaveVanilla(); } finally { wrote = false; }
            return false;
        }
#endif
        // a practice world must not overwrite the real mp_save. saveandquit still returns to the menu.
        if (SavesystemPatch.PreserveSave && !force)
            return false;

        if (!force) {
            SavesystemPatch.savedatapathreplacement = SavesystemPatch.mpsavefolder;
            var OG_LOCAL_BODY = Util.GetLocalBody();

            try {

                if (Multiplayer.IsNetworkActiveAndIsServer()) {

                    if (!Directory.Exists(SavesystemPatch.mpsavefolder)) {
                        Directory.CreateDirectory(SavesystemPatch.mpsavefolder);
                    }

                    var midlevel = !ServerMain.CheckIfEnoughPeopleAreAtLayerFinish();

                    try {

                        // because force is false it has to be user clicking on the save button
                        // make folders for each player name
                        // and rerun SaveGame function for every player (set the PlayerCamera.main.body or override the body getter)
                        // and last do the local character but for default  SavesystemPatch.GetPersistentDataPath()  so that the game knows that there is a save 


                        foreach (var bodyplr in ScavPlayer.BodyToPlayerDict) {
                            
                            SavesystemPatch.savedatapathreplacement = Path.Combine(SavesystemPatch.mpsavefolder, bodyplr.Value.GetPersistentId());

                            try {
                                try {
                                    if (!midlevel) { // saved on finish, must respawn characters
                                        if (!bodyplr.Key.alive) {

                                            if (Multiplayer.rules.CanReviveOnNextLevel()) {
                                                //bodyplr.Value.Server_RespawnCharacter(PlayerCamera.main.body.transform.position, !Multiplayer.rules.RespawnKeepInventory);
                                                bodyplr.Value.Server_RespawnCharacter(OG_LOCAL_BODY.transform.position, !midlevel);
                                            }

                                            
                                        }

                                    }
                                    bodyplr.Value.ResetEntropy();
                                } catch (Exception e) {
                                    log.error($"SaveGame_MultiplayerPatch: PREPARING TO SAVE {bodyplr.Value.ToString()}:\n{e.ToString()}");
                                }

                                var folder = SavesystemPatch.savedatapathreplacement;
                                PlayerCheckpoint.CommitBody(folder, WriteForced(bodyplr.Key), bodyplr.Key, null);
                            } catch (Exception e) {
                                log.error($"SaveGame_MultiplayerPatch: SAVING {bodyplr.Value.ToString()}:\n{e.ToString()}");
                            }
                        }

                        PlayerCamera.main.body = OG_LOCAL_BODY;
                        SavesystemPatch.savedatapathreplacement = SavesystemPatch.mpsavefolder;
                        force = false;


                    }   catch (Exception e) {
                        log.error($"SaveGame_MultiplayerPatch: SAVING PLAYERS\n{e.ToString()}");
                    }

                    

                    // save session header
                    {
                        var dict = new Dictionary<string, object>();

                        dict["hello"] = "Multiplayer Mod created by Krokosha666";
                        dict["MPVERSION"] = Plugin.MOD_VERSION;
                        dict["GAMEVERSION"] = Application.version;
                        dict["SAVEID"] = WoundView.view.cInfo[2];
                        dict["LEVEL"] = midlevel;
                        dict["RULES"] = Multiplayer.rules;
                dict[AchievementBreakSync.SaveHeaderKey] = SteamManager.disableAchievements;
#if FULLGAME
                        SavedLayerModifier.WriteMultiplayer(dict, midlevel);
#else
                        dict["MODIFIER"] = midlevel ? (WorldMP.GetLayerModifier()?.modifierIndex ?? -1) : -1;
#endif
                        dict["PLRPOS"] = ScavPlayer.BodyToPlayerDict.ToDictionary(x => x.Value.GetPersistentId(), x => (x.Key.transform.position.x, x.Key.transform.position.y));
#if FULLGAME
                        var poses = PlayerPlacementCheckpoint.Capture();
                        dict["PLRPOS"] = poses.ToDictionary(p => p.Key, p => (p.Value.x, p.Value.y));
                        dict["PLRPOSE"] = poses;
                        PlayerCheckpoint.CaptureLayerState(dict, midlevel);
                        var recipeIntel = RecipeProgress.CaptureForSave();
                        if (recipeIntel != null) dict["RECIPES"] = recipeIntel;
#endif

                        string serialized = JsonConvert.SerializeObject(dict, Formatting.Indented);
#if !RELEASE 
                        log.l($"SHIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIII:\n{serialized}");
#endif
                        var rulespath = Path.Combine(SavesystemPatch.mpsavefolder, SavesystemPatch.mpsaveheaderfile);

                        File.WriteAllText(rulespath, serialized);
                    }


#if FULLGAME // world snapshot gives "same terrain" on load; demo keeps the original guard
                    // saving world data
                    if (midlevel) {
                        try {
                            // tiles
                            {
                                var worldtilesfile = Path.Combine(SavesystemPatch.mpsavefolder, "world_tiles.bin");

                                File.WriteAllBytes(worldtilesfile, SavesystemPatch.SerializeWorldBlocks());
                            }
                            // fluids
                            {
                                var worldtilesfile = Path.Combine(SavesystemPatch.mpsavefolder, "world_fluid.bin");

                                File.WriteAllBytes(worldtilesfile, SavesystemPatch.SerializeWorldFluids());
                            }

                            

                            File.WriteAllBytes(Path.Combine(SavesystemPatch.mpsavefolder, "world_objects.bin"), SavesystemPatch.SerializeWorldObjects());

                        } catch (Exception e) {
                            log.error($"SaveGame_MultiplayerPatch: SAVING WORLD\n{e.ToString()}");
                        }
                    }
#endif

                }

            }  catch (Exception e) {
                log.error($"SaveGame_MultiplayerPatch\n{e.ToString()}");
            }
            SaveSystem_HasSave_MultiplayerPatch.force = false;
            SavesystemPatch.savedatapathreplacement = SavesystemPatch.GetPersistentDataPathToSave();
            force = false;
            PlayerCamera.main.body = OG_LOCAL_BODY;

        }
        log.l($"SAVING TO FILE: {SavesystemPatch.savedatapathreplacement}");
        wrote = true;
        return true;
    }


}

[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.TryLoadGame))]
public static class SaveSystem_LoadGame_MultiplayerPatch {
    public static WorldGeneration world => WorldGeneration.world;
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        var code = SavesystemPatch.RouteSaveDelete(instructions).ToList();
        var deserialize = AccessTools.Method(typeof(JToken), nameof(JToken.ToObject), Type.EmptyTypes, new[] { typeof(List<(string, string)>) });
        var decode = AccessTools.Method(typeof(SaveSystem), nameof(SaveSystem.TupleListToDic));
        for (int i = 1; i < code.Count; i++) {
            if (!code[i - 1].Calls(deserialize) || !code[i].Calls(decode)) continue;
            code[i - 1].opcode = OpCodes.Nop;
            code[i - 1].operand = null;
            code[i].opcode = OpCodes.Call;
            code[i].operand = AccessTools.Method(typeof(SaveSystem_LoadGame_MultiplayerPatch), nameof(DecodeRunSettings));
            return code;
        }
        log.warn("SaveSystem.TryLoadGame: run settings decoder call not found.");
        return code;
    }

    private static Dictionary<string, object> DecodeRunSettings(JToken saved) {
        if (Net.IsRunning)
            return CasualtiesMultiplayerAPI.BattleRoyale.ResolveHostRunSettings(RunSettingsCodec.DecodeSaved(saved));
        return SaveSystem.TupleListToDic(saved.ToObject<List<(string, string)>>());
    }


    static bool force = false;

    // late join applies one folder. the multiplayer postfix must not run its lobby walk.
    internal static void ForceLoad() {
        force = true;
        try {
            SaveSystem.TryLoadGame();
        } finally {
            force = false;
        }
    }

    static bool Prefix(ref bool __state) {
        if (!Net.IsRunning) return true;
        // map debug and the tutorial leave the files on disk and start from an empty body.
        if (SavesystemPatch.PreserveSave && !force) {
            __state = false;
            SaveSystem.loadedRun = false;
            return false;
        }
        __state = SaveSystem.loadedRun;
        if (Multiplayer.IsNetworkActiveAndIsClient()) {
            return false;
        }

        if (!force) {
            var OG_LOCAL_BODY = Util.GetLocalBody();
            SavesystemPatch.savedatapathreplacement = SavesystemPatch.GetTheOnePersistentDataPathWithSaveFile();
            if (!DedicatedServer.Active) PlayerCamera.main.body = OG_LOCAL_BODY;

        }

        if (!SaveSystem.loadedRun) { // og wouldnt trigger
            return false;
        }

        if (!force && TransferTransport.SkipTransferredRootBody()) {
            log.l("Host transfer: new host has no saved character; keeping their fresh character.");
            return false;
        }

        

        // World pass only queues DeferredPlayerSaveRestore in Postfix.
        // Applying the host inventory here would duplicate gear on the player pass.
        if (!force) {
            SaveSystem.runToLoad = "";
            return false;
        }
        // Only the working player copy is exposed to the native decoder.
        SaveSystem.runToLoad = Path.Combine(SavesystemPatch.savedatapathreplacement, "save.sv");
        return true;
    }
    static void Postfix(ref bool __state, bool __runOriginal) {
        if (!Net.IsRunning) return;
        // The loader writes liquid fields directly, after the item's Awake has run.
        if (__runOriginal && __state && PlayerCamera.main != null && PlayerCamera.main.body != null) {
            foreach (var item in PlayerCamera.main.body.GetComponentsInChildren<Item>(true)) {
                if (item.TryGetComponent(out WaterContainerItem water))
                    LiquidSanitize.Clean(water, "SaveSystem.TryLoadGame");
                if (item.TryGetComponent(out NonDescriptCan can))
                    LiquidSanitize.Clean(can);
            }
        }
        // the per-player load. the lobby walk calls back in with force set, and this is the pass that applied the body.
        if (force)
            PlayerCheckpoint.ReadCrafted(SavesystemPatch.savedatapathreplacement);
        if (!force ) {
            SaveSystem.loadedRun = __state;

            SavesystemPatch.savedatapathreplacement = SavesystemPatch.mpsavefolder;
            var OG_LOCAL_BODY = DedicatedServer.Active ? PlayerCamera.main?.body : Util.GetLocalBody();
            try {

                var mpsavedir = SavesystemPatch.mpsavefolder;
                if (Multiplayer.IsNetworkActiveAndIsServer() && SaveSystem.loadedRun && Directory.Exists(mpsavedir)) {
                    Multiplayer.DoMultiplayerStatusMessageLog("Attempting to load a multiplayer save.");

                    try {
                        var rulespath = Path.Combine(mpsavedir, SavesystemPatch.mpsaveheaderfile);
                        if (File.Exists(rulespath)) {

                           


                            bool MIDLEVEL = false;
                            Dictionary<string, (float, float)> PLRPOS = new Dictionary<string, (float, float)>();

                            // read session header
                            {
                                var text = File.ReadAllText(rulespath);

                                var jObject = JObject.Parse(text);
                                var MPVERSION = (string)jObject.GetValue("MPVERSION");
                                var GAMEVERSION = (string)jObject.GetValue("GAMEVERSION");

                                var SAVEID = (int)jObject.GetValue("SAVEID");
                                MIDLEVEL = (bool)jObject.GetValue("LEVEL");
                                PLRPOS = jObject.GetValue("PLRPOS").ToObject<Dictionary<string, (float, float)>>();


                                if (MIDLEVEL) {
#if FULLGAME
                                    SavedLayerModifier.Queue(world, jObject);
                                    TpDoors.QueueLoad(world, jObject[TpDoors.SaveKey]);
#else
                                    var MODIFIER = jObject.Value<int?>("MODIFIER") ?? -1;
                                    if ((uint)MODIFIER < (uint)LayerModifier.availableModifiers.Length) {
                                        world.StartCoroutine(Util._CoroutineCallLambdaWhen(Util.IsWorldGenerated, () => {
                                            var mod = LayerModifier.availableModifiers[MODIFIER];
                                            mod.Initialize(world);
                                            mod.active = true;
                                        }));
                                    }
#endif
                                }


                                if (MIDLEVEL) {
#if FULLGAME
                                    if (Util.GameIsFull()) log.l("LOAD: current-layer checkpoint; player bodies will restore after world generation");
                                    else
#endif
                                    log.l($"TODO: LEVEL THING FORGOR WHAT ITS FOR");
                                }

                                if (MPVERSION != Plugin.MOD_VERSION) {
                                    log.warn($"LoadGame_MultiplayerPatch: Mismatching mod version! file:{MPVERSION} current: {Plugin.MOD_VERSION}");
                                }
                                if (GAMEVERSION != Application.version) {
                                    log.warn($"LoadGame_MultiplayerPatch: Mismatching game version! file:{GAMEVERSION} current: {Application.version}");
                                }

                                if (SAVEID != WoundView.view.cInfo[2]) {
#if !RELEASE
                                    log.warn("LoadGame_MultiplayerPatch: Save ID doesn't match the save.sv!");
#endif
                                }

                                // RULES in older saves is intentionally ignored:
                                // loading must keep the current lobby/UI rules.
                                if (SavesystemPatch.DebugWorldUsesSave) Multiplayer.rules.DebugWorldSaveSystem = true;
                                if (jObject.Value<bool?>(AchievementBreakSync.SaveHeaderKey) == true) AchievementBreakSync.ApplyLocal(true);
                            }

#if FULLGAME
                            if (MIDLEVEL) {
                                // Missing tiles must still enter preflight and report
                                // an incomplete checkpoint instead of quietly loading
                                // a fresh world under the saved player inventory.
                                WorldMP.aaaaaaaaaaaaaaaaaaaaaaaaaaa = Array.Empty<byte>();
                                try {
                                    {
                                        var tilespath = Path.Combine(mpsavedir, "world_tiles.bin");
                                        if (File.Exists(tilespath)) {
                                            WorldMP.aaaaaaaaaaaaaaaaaaaaaaaaaaa = File.ReadAllBytes(tilespath);
                                        }
                                    }
                                    {
                                        var fluidspath = Path.Combine(mpsavedir, "world_fluid.bin");
                                        if (File.Exists(fluidspath)) {
                                            WorldMP.ccccccccccccccccccccccccccc = File.ReadAllBytes(fluidspath);
                                        }
                                    }
                                    {
                                        var objectspath = Path.Combine(mpsavedir, "world_objects.bin");
                                        if (File.Exists(objectspath)) {
                                            WorldMP.bbbbbbbbbbbbbbbbbbbbbbbbbbb = File.ReadAllBytes(objectspath);
                                        }
                                    }
                                }  catch (Exception e) {
                                    log.error($"LoadGame_MultiplayerPatch: READING WORLD\n{e.ToString()}");
                                }
                                try {
                                    var tp = Path.Combine(mpsavedir, "world_tiles.bin");
                                    var fp = Path.Combine(mpsavedir, "world_fluid.bin");
                                    var op = Path.Combine(mpsavedir, "world_objects.bin");
                                    log.l($"LOAD: world snapshot tiles={(File.Exists(tp) ? new FileInfo(tp).Length : -1)} fluids={(File.Exists(fp) ? new FileInfo(fp).Length : -1)} objects={(File.Exists(op) ? new FileInfo(op).Length : -1)}");
                                } catch { }
                            }
#endif

                            // now read all the players
#if FULLGAME
                            if (Util.GameIsFull()) {
                                DeferredPlayerSaveRestore.Queue(mpsavedir, MIDLEVEL);
                            } else {
#endif

                            try {
                                SharedMain.CreatePlayerCharacters();

                                foreach (var bodyplr in ScavPlayer.BodyToPlayerDict) {
                                    var presistentid = bodyplr.Value.GetPersistentId();
                                    SavesystemPatch.savedatapathreplacement = Path.Combine(mpsavedir, presistentid);


#if !RELEASE && false // nah fuck this shit 
                                    if (MIDLEVEL && PLRPOS.TryGetValue(presistentid, out var plrpos)) {
                                        bodyplr.Key.transform.position = new Vector2(plrpos.Item1, plrpos.Item2);
                                        bodyplr.Value.Server_RemindPlayersCurrentState();  
                                    }
#endif
                                    
                                    if (Directory.Exists(SavesystemPatch.savedatapathreplacement)) {
                                        try {
                                            SaveSystem_HasSave_MultiplayerPatch.force = true;
                                            SaveSystem.loadedRun = true;
                                            force = true;
                                            PlayerCamera.main.body = bodyplr.Key;
#if !RELEASE 
                                            log.l("PATH BEFORE CALLING TryLoadGame: " + SavesystemPatch.savedatapathreplacement);
#endif
                                            SaveSystem.TryLoadGame();

                                            // immidiately register allat
                                            foreach (var item in bodyplr.Key.GetAllItemsThorough()) {
                                                if (NetObjectRegistry.ObjectShouldBeSynced(item.gameObject)) {
                                                    var si = NetObjectRegistry.Server_EnsureItemIsNetworkRegistered(item.gameObject);
                                                    //if (si != null)  NetObjectRegistry.Server_QueueSync(si);
                                                    
                                                }// tp 0,-512 @a
                                            }

                                            bodyplr.Value.ServerPlayerState.loaded_save = true;
                                        } catch (Exception e) {
                                            log.error($"LoadGame_MultiplayerPatch: READING {bodyplr.Value.ToString()}:\nPATH: {SavesystemPatch.savedatapathreplacement}\n{e.ToString()}");
                                        }
                                    } else {
                                        log.warn($"LoadGame_MultiplayerPatch: SAVE FILE NOT FOUND FOR {bodyplr.Value}");
                                    }
                                }

                                if (Con.IsConsoleOpen()) { // close it
                                    ConsoleScript.instance.ToggleActiveState();
                                }

                            } catch (Exception e) {
                                log.error($"LoadGame_MultiplayerPatch: READING PLAYERS\n{e.ToString()}");
                            }

                            SaveSystem.loadedRun = true;
                            SaveSystem_HasSave_MultiplayerPatch.force = false;
                            SavesystemPatch.savedatapathreplacement = mpsavedir;
                            force = false;
                            PlayerCamera.main.body = OG_LOCAL_BODY;
                            PlayerCheckpoint.ApplyLocalCraftMarkers();


                            try {
                                foreach (var bodyplr in ScavPlayer.BodyToPlayerDict) {
                                    if (!bodyplr.Value.ServerPlayerState.loaded_save) {
                                        var msg = $"LoadGame_MultiplayerPatch: COULD NOT FIND PLAYER TO LOAD: {bodyplr.Value}";
                                        log.warn(msg);
                                    }
                                }
                            } catch (Exception e) {
                                log.error($"LoadGame_MultiplayerPatch: TEST\n{e.ToString()}");
                            }
#if FULLGAME
                            }
#endif


                        } else {
                            throw new Exception("Multiplayer rules file does not exist.");
                        }
                    }
                    catch (Exception e) {
                        log.error($"LoadGame_MultiplayerPatch: READING\n{e.ToString()}");
                    }


                    SaveSystem.loadedRun = true;
                    SaveSystem_HasSave_MultiplayerPatch.force = false;
                    SavesystemPatch.savedatapathreplacement = SavesystemPatch.vanillasavefolder;
                    force = false;
                    PlayerCamera.main.body = OG_LOCAL_BODY;
                }
            } catch (Exception e) {
                log.error($"LoadGame_MultiplayerPatch\n{e.ToString()}");
            }
            SaveSystem_HasSave_MultiplayerPatch.force = false;
            SavesystemPatch.savedatapathreplacement = SavesystemPatch.vanillasavefolder;
            force = false;
            PlayerCamera.main.body = OG_LOCAL_BODY;
        }
    }
}


// CUCoreLib 1.2 still assumes a single root save.sv. Never let its provider
// edit that unrelated file, or run twice on the outer multiplayer save call.
[HarmonyPatch]
internal static class LegacyProviderPath {
    static System.Reflection.MethodBase TargetMethod() =>
        AccessTools.Method("CUCoreLib.Saving.SaveCoordinator:TryGetSavePath");
    static bool Prepare() => TargetMethod() != null;
    static void Postfix(ref bool __result) {
        if (!Net.IsRunning) __result = false;
    }
}

[HarmonyPatch]
internal static class LegacyProviderWrite {
    static System.Reflection.MethodBase TargetMethod() =>
        AccessTools.Method("CUCoreLib.Saving.SaveCoordinator:EmbedIntoSaveFile");
    static bool Prepare() => TargetMethod() != null;
    static bool Prefix() => Net.IsRunning && SaveSystem_SaveGame_MultiplayerPatch.NativeWriter;
}

public static class SavesystemPatch {
    public static string savedatapathreplacement = "";
    // set for map debug and the tutorial. those sessions neither read nor write mp_save.
    internal static bool PreserveSave;
    internal static bool DebugWorldUsesSave;
    const string _mpsavefolder_name = ".coop4";
    public static string MultiplayerSaveRoot {
        get {
            if (DedicatedServer.Active) return Path.Combine(DedicatedServer.Root, _mpsavefolder_name);
#if FULLGAME && TESTING
            // Keep opt-in integration fixtures away from the user's real run.
            string fixture = Environment.GetEnvironmentVariable("CT_ENDING_TEST_SAVE");
            if (Environment.GetCommandLineArgs().Contains("--mp-ending-test") && !string.IsNullOrEmpty(fixture)) return fixture;
#endif
            return Path.Combine(Application.persistentDataPath, _mpsavefolder_name);
        }
    }
    public static string mpsavefolder {
        get {
#if FULLGAME
            // Never initialize or expose MP slot storage outside a room.
            if (SaveSlots.Enabled && Net.IsRunning) return SaveSlots.DirectoryPath;
#endif
            return MultiplayerSaveRoot;
        }
    }
    public static string vanillasavefolder => DedicatedServer.Active ? MultiplayerSaveRoot : Application.persistentDataPath;
    public const string mpsaveheaderfile = "mp_rules.json";

    public static bool HasAnySaveFile() {
        return HasVanillaSaveFile() || HasMultiplayerSaveFile();
    }
    public static bool HasOnlyVanillaSaveFile() {
        return HasVanillaSaveFile() && !HasMultiplayerSaveFile();
    }
    public static bool HasVanillaSaveFile() {
        return Directory.Exists(vanillasavefolder) && Directory.EnumerateFiles(vanillasavefolder, "*.sv").Any();
    }
    public static bool HasMultiplayerSaveFile() {
#if FULLGAME
        if (SaveSlots.Enabled) return (Net.IsRunning || DedicatedServer.Active) && SaveSlots.HasSave;
#endif
        if (File.Exists(mpsavefolder + "\\save.sv"))
            return true;
        if (!Directory.Exists(mpsavefolder))
            return false;
        foreach (var dir in Directory.GetDirectories(mpsavefolder)) {
            if (File.Exists(Path.Combine(dir, "save.sv")))
                return true;
        }
        return false;
    }

    public static void UpdatePersistentDataPathCuzMultiplayer() {
        SavesystemPatch.savedatapathreplacement = SavesystemPatch.GetTheOnePersistentDataPathWithSaveFile();
        if (Util.IsInMainMenu() && !DedicatedServer.Active) RefreshMainMenuSavePreview();
    }

    internal static void RefreshMainMenuSavePreview() {
        var menu = PreRunScript.instance;
        if (menu != null && menu.loadButton != null)
            menu.loadButton.interactable = !Net.IsRunning || (Net.IsServer && HasMultiplayerSaveFile());
    }

    internal static string GetTheOnePersistentDataPathWithSaveFile() {
        if (DedicatedServer.Active) return mpsavefolder;

#if FULLGAME
        if (Net.IsRunning) {
            if (SaveSlots.Enabled && HasMultiplayerSaveFile())
                return Util.IsInWorld() || SaveSlots.LoadPrepared ? mpsavefolder : SaveSlots.PreviewDirectory;
            return mpsavefolder;
        }
        return Application.persistentDataPath;
#else
        if (Net.IsRunning && HasMultiplayerSaveFile()) return mpsavefolder;
        return Application.persistentDataPath;
#endif
    }
    internal static string GetPersistentDataPathToSave() {
        if (DedicatedServer.Active) return mpsavefolder;

        if (Net.IsRunning) {
            return mpsavefolder;
        }

        return Application.persistentDataPath;
    }
    internal static void DeleteMPSave() {
#if FULLGAME
        if (SaveSlots.Enabled) { SaveSlots.BeginNewRun(); return; }
#endif
        if (Directory.Exists(mpsavefolder)) {
            try {
                Directory.Delete(mpsavefolder, true);
            } catch (Exception e) {
                log.error($"LoadGame_MultiplayerPatch: DELETING SAVE\n{e.ToString()}");
            }
        }
    }


    internal static IEnumerable<CodeInstruction> RouteSaveDelete(IEnumerable<CodeInstruction> instructions) {
        var delete = AccessTools.Method(typeof(File), nameof(File.Delete), new Type[] { typeof(string) });
        var codes = new List<CodeInstruction>(instructions);
        for (int i = 0; i < codes.Count; i++) {
            if (delete != null && codes[i].Calls(delete))
                codes[i].operand = AccessTools.Method(typeof(SavesystemPatch), nameof(DeleteSolo));
        }
        return codes;
    }



    static void DeleteSolo(string file) { if (!Net.IsRunning) File.Delete(file); }

    #region SERIALIZERS

    public static WorldGeneration world => WorldGeneration.world;
    //public static Traverse worldBlocks_field => Traverse.Create(WorldGeneration.world).Field("worldBlocks");
    //public static ushort[,] worldBlocks => (ushort[,])worldBlocks_field.GetValue();
    public static ushort[,] worldBlocks => WorldGeneration.world.worldBlocks;
    public static byte[,] fluid => FluidManager.main.fluid;


    public static byte[] SerializeWorldBlocks() {
        var byteblocks = new byte[world.width * world.height];

        var blocks = worldBlocks;
        // flatten the 2d array
        // and convert to bytes cuz the block ids are far from going above 255


        for (int y = 0; y < world.height; y++) {
            for (int x = 0; x < world.width; x++) {
                byteblocks[y * world.width + x] = (byte)blocks[x, y];
            }
        }

        byteblocks = Util.Compress(byteblocks);

        //var base64 = Convert.ToBase64String(byteblocks);
        //
        //Plugin.log.LogInfo($"TEMP DEV: Compressed map data size: {base64.Length}\n#################################\n{base64}\n#################################");
        //
        //return base64;
        return byteblocks;
    }


    public static void DeserializeWorldBlocks(in byte[] mapdata) {
        try {
            var mapblocks = Util.Decompress(mapdata);

            var blocks = worldBlocks;
            for (int y = 0; y < world.height; y++) {
                for (int x = 0; x < world.width; x++) {
                    blocks[x, y] = (ushort)mapblocks[y * world.width + x];
                }
            }

            world.UpdateWorld();
        } catch (Exception e) {
            log.error($"Failed to load map blocks: {e}");
#if FULLGAME
            if (WorldSnapshotTransfer.SnapshotMode) throw;
#endif
        }
    }



    public static byte[] SerializeWorldFluids() {
        var bytefluids = new byte[world.width * world.height];

        var f = fluid;
        // flatten the 2d array
        // and convert to bytes cuz the block ids are far from going above 255


        for (int y = 0; y < world.height; y++) {
            for (int x = 0; x < world.width; x++) {
                bytefluids[y * world.width + x] = (byte)f[x, y];
            }
        }

        bytefluids = Util.Compress(bytefluids);

        return bytefluids;
    }


    public static void DeserializeWorldFluids(in byte[] mapdata) {
        try {
            var mapfluidss = Util.Decompress(mapdata);

            var f = fluid;
            for (int y = 0; y < world.height; y++) {
                for (int x = 0; x < world.width; x++) {
                    f[x, y] = (byte)mapfluidss[y * world.width + x];
                }
            }

            world.UpdateWorld();
        } catch (Exception e) {
            log.error($"Failed to load map fluid: {e}");
#if FULLGAME
            if (WorldSnapshotTransfer.SnapshotMode) throw;
#endif
        }
    }



#if FULLGAME
    public static byte[] SerializeWorldObjects() {
        return WorldObjectSnapshot.Serialize();
    }
    public static void DeserializeWorldObjects(byte[] data) {
        WorldObjectSnapshot.Deserialize(data);
    }
#else
#if !RELEASE
    public static byte[] SerializeWorldObjects() {

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);



        return new byte[0];
    }
#endif
#endif


    #endregion




}


