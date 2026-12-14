using System;
using System.IO;
using System.Linq;
using CuSave.Contracts;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CuSave.Runtime;

internal sealed class SinglePlayer : ISinglePlayerSlots {
    readonly SlotService service;
    SaveSlotStore store;
    int active, loading, target;
    string staging, targetName;
    bool entered, published, exiting, allowSerializer;
    float loadStarted;
    WorldGeneration exitWorld;
    internal SinglePlayer(SlotService service) { this.service = service; }
    bool Solo => service.Context().Role == SaveRole.Solo;
    public bool LoadPrepared => loading != 0;
    public bool Writing => staging != null;
    public string ReadPath => staging ?? (LoadPrepared ? Store.Working : PreviewPath());
    public string WritePath => staging ?? throw new InvalidOperationException("No single-player save transaction.");
    public bool HasSave => LoadPrepared ? File.Exists(Path.Combine(Store.Working, "save.sv")) : FirstSlot() > 0;

    internal SaveSlotStore Store {
        get {
            if (!Solo) throw new InvalidOperationException("Single-player slots disabled in a room.");
            if (store != null) return store;
            store = new SaveSlotStore(SlotService.SoloRoot(), false, service.Context);
            try {
                var source = Path.Combine(Application.persistentDataPath, "save.sv");
                if (!store.HasAny && File.Exists(source)) {
                    var meta = Metadata("旧存档（自动迁移）");
                    meta.savedAtUnix = new DateTimeOffset(File.GetLastWriteTimeUtc(source)).ToUnixTimeSeconds();
                    meta.layer = ValidateFile(source).Value<int>("biome");
                    store.CopySoloLegacy(source, meta, folder => ValidateFile(Path.Combine(folder, "save.sv")));
                }
            } catch (Exception e) { service.Log("Legacy save retained: " + e); }
            try { active = store.ReadActive(); }
            catch (Exception e) { service.Log("Invalid slot preference: " + e); }
            return store;
        }
    }
    SlotMeta Metadata(string name) {
        var context = service.Context();
        return new SlotMeta { name = name, mode = "sp", hostName = "单人", playerCount = 1,
            savedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), modVersion = context.Version, buildTag = context.Build };
    }
    int FirstSlot() {
        var slots = Store;
        foreach (int i in Enumerable.Range(1, SaveSlotStore.Count).OrderBy(i => i == active ? 0 : 1)) {
            try { if (slots.Read(i) != null) return i; }
            catch (Exception e) { service.Log($"SP slot {i}: {e.Message}"); }
        }
        return 0;
    }
    string PreviewPath() {
        int slot = FirstSlot();
        return slot > 0 ? Store.Data(slot) : Store.Working;
    }
    internal static JObject ValidateFile(string file) {
        var data = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(file)));
        _ = new SavePreview(data);
        return data;
    }
    void Remember(int slot) {
        active = slot;
        try { Store.WriteActive(slot); }
        catch (Exception e) { service.Log("Could not remember active slot: " + e); }
    }
    public void NewRun() {
        if (!Solo || Writing || exiting) return;
        Store.ResetWorking();
        MenuStarted();
        Remember(0);
    }
    public void MenuStarted() { loading = 0; entered = false; }
    internal void Tick() {
        if (!LoadPrepared) return;
        if (!Solo) { MenuStarted(); return; }
        if (WorldGeneration.world != null) { entered = true; return; }
        if (entered || Time.realtimeSinceStartup - loadStarted > 15f) {
            MenuStarted();
            RefreshPreview();
        }
    }
    public bool BeforeLoadRun() {
        if (!Solo) return false;
        if (LoadPrepared) return true;
        if (Writing || exiting || service.Picker.IsOpen) return false;
        service.Picker.Open(SlotPage.SoloLoad, (slot, _) => {
            var menu = PreRunScript.instance;
            if (!Solo || menu == null || LoadPrepared || Writing) return;
            try {
                Store.PrepareLoad(slot, d => ValidateFile(Path.Combine(d, "save.sv")));
                var data = ValidateFile(Path.Combine(Store.Working, "save.sv"));
                int chr = new SavePreview(data).Character;
                Traverse.Create(menu).Field("savedCharacter").SetValue(chr);
                PreRunScript.characterSelected = chr;
                loading = slot; entered = false; loadStarted = Time.realtimeSinceStartup;
                menu.LoadRun();
                if (!menu.startedLoading) { MenuStarted(); return; }
                Remember(slot);
            } catch (Exception e) {
                MenuStarted();
                service.Report(true, "读取失败，原槽位保留。", e);
            }
        });
        return false;
    }
    public bool BeforeExit() {
        if (!Solo || service.Context().Preserve) return true;
        if (exiting) return !Writing && !published && ReferenceEquals(exitWorld, WorldGeneration.world);
        Select(true, false);
        return false;
    }
    public void SaveCurrentLayer() => Select(true, true);
    void Select(bool leave, bool current) {
        var context = service.Context();
        if (!Solo || context.Preserve || !context.WorldReady || Writing || exiting || service.Picker.IsOpen) return;
        var world = WorldGeneration.world;
        service.Picker.Open(SlotPage.SoloSave, (slot, name) => {
            if (world == null || !ReferenceEquals(world, WorldGeneration.world) || !Solo ||
                !service.Context().WorldReady || service.Context().Preserve) return;
            if (!leave) { Write(slot, name, false); return; }
            Exit(world, slot, name, current);
        });
    }
    void Exit(WorldGeneration world, int slot, string name, bool current) {
        int deepest = PlayerPrefs.GetInt("deepestlayer"), traveled = world.totalTraveled;
        float loot = world.lootRarityMultiplier, traps = world.trapRarityMultiplier;
        var body = world.body;
        if (body == null) throw new InvalidOperationException("No local character to save.");
        bool walking = body.forceWalk;
        var skills = body.skills;
        string previous = skills == null ? null : JsonConvert.SerializeObject(skills);
        published = false;
        exiting = true; exitWorld = world; target = slot; targetName = name;
        try {
            if (current) {
                Write(slot, name, true);
                PlayerCamera.main.ToMainMenu();
            } else {
                world.SaveAndExit(); // re-enter once. BeforeSaveGame commits before ToMainMenu.
                if (!published) throw new IOException("The save entry was intercepted.");
            }
        } catch (Exception e) {
            if (!published && world != null && ReferenceEquals(world, WorldGeneration.world)) {
                world.lootRarityMultiplier = loot; world.trapRarityMultiplier = traps;
                world.totalTraveled = traveled; PlayerPrefs.SetInt("deepestlayer", deepest);
                if (body != null) body.forceWalk = walking;
                if (skills != null) {
                    try { JsonConvert.PopulateObject(previous, skills); }
                    catch (Exception restore) { service.Log("Progress rollback: " + restore); }
                }
            }
            service.Report(true, published ? "已保存，但返回菜单失败。" : "保存失败，原槽位保留。", e);
        } finally { exiting = false; target = 0; targetName = null; exitWorld = null; }
    }
    public bool BeforeSaveGame() {
        if (Writing) {
            if (!allowSerializer) throw new InvalidOperationException("Nested SaveGame.");
            allowSerializer = false;
            return true;
        }
        if (!Solo || service.Context().Preserve) return false;
        if (exiting) {
            if (published || !ReferenceEquals(exitWorld, WorldGeneration.world))
                throw new InvalidOperationException("Duplicate or stale exit.");
            Write(target, targetName, false);
        } else {
            // A direct call has no implicit permission to overwrite a prior run.
            Select(false, false);
        }
        return false;
    }
    void Write(int slot, string name, bool current) {
        var world = WorldGeneration.world;
        if (Writing || world == null) throw new InvalidOperationException("Save unavailable.");
        var meta = Metadata(SaveSlotStore.CleanName(name));
        var request = new SaveRequest(new SaveOperationId(Guid.NewGuid()), SaveKind.Single, service.Context(), slot, meta);
        Store.Publish(request, tx => {
            int depth = world.biomeDepth;
            staging = tx.DirectoryPath;
            try {
                if (current) world.biomeDepth--;
                allowSerializer = true;
                SaveSystem.SaveGame();
                if (allowSerializer) throw new InvalidOperationException("Missing save hook.");
                string path = Path.Combine(staging, "save.sv");
                var data = ValidateFile(path);
                if (current) {
                    var mod = LayerModifier.availableModifiers.FirstOrDefault(x => x != null && x.active);
                    data["MODIFIER"] = mod?.modifierIndex ?? -1;
                    if (mod is TurbulentModifier) data["MODIFIER_GRAVITY"] = Physics2D.gravity.y;
                    File.WriteAllBytes(path, SaveSystem.Zip(data.ToString(Formatting.None)));
                    data = ValidateFile(path);
                    if (data.Value<int>("biome") != depth) throw new InvalidDataException("Saved layer changed.");
                }
                meta.layer = data.Value<int>("biome");
                tx.Commit();
            } finally { allowSerializer = false; staging = null; if (current && world != null) world.biomeDepth = depth; }
        });
        published = true;
        Remember(slot);
        MenuStarted();
    }
    public void RefreshPreview() {
        var menu = PreRunScript.instance;
        if (!Solo || menu == null || menu.loadButton == null) return;
        bool has = HasSave;
        menu.loadButton.interactable = has;
        if (menu.loadButtonImage != null) menu.loadButtonImage.enabled = false;
        if (menu.saveTimeText != null) menu.saveTimeText.text = Locale.GetOther("savecontinuemenu");
        if (!has) return;
        try {
            var data = new SavePreview(ValidateFile(Path.Combine(ReadPath, "save.sv")));
            if (menu.loadButtonImage != null) {
                menu.loadButtonImage.sprite = Resources.Load<Sprite>("BiomeIcon/" + (data.Layer + 1));
                menu.loadButtonImage.enabled = true;
            }
            if (menu.saveTimeText != null)
                menu.saveTimeText.text += " (" + data.Elapsed + ")";
            Traverse.Create(menu).Field("savedCharacter").SetValue(data.Character);
        } catch (Exception e) {
            // A damaged preview must not hide the other four slots.
            if (menu.loadButtonImage != null) menu.loadButtonImage.enabled = false;
            service.Log("Preview failed: " + e);
        }
    }
}
