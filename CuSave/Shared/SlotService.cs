using System;
using System.IO;
using CuSave.Contracts;
using UnityEngine;

namespace CuSave.Runtime;

// Instantiated once, either by CuSave or by the embedded fallback in Coop.
internal sealed class SlotService : ICuSaveService {
    readonly ICoopSaveHost host;
    readonly Action<string> log;
    readonly Guid soloSession = Guid.NewGuid();
    readonly SinglePlayer single;
    readonly SlotScreen screen;
    ISlotStore multiplayer;
    string multiplayerRoot;
    Action deferred;
    int queuedFrame;

    internal SlotService(ICoopSaveHost host, Action<string> log) {
        this.host = host;
        this.log = log;
        single = new SinglePlayer(this);
        screen = new SlotScreen(this);
    }

    public int ApiMajor => SavePolicy.Api;
    public SaveCapabilities Capabilities => SaveCapabilities.Required;
    public ISinglePlayerSlots Single => single;
    public ISlotPicker Picker => screen;
    internal SaveContext Context() {
        if (host != null) return host.GetContext();
        var w = WorldGeneration.world;
        bool excluded = w != null && (w.biomeOverride == WorldGeneration.OverrideSceneType.Tutorial ||
                                      w.biomeOverride == WorldGeneration.OverrideSceneType.Debug);
        return new SaveContext(SaveRole.Solo, soloSession, w == null ? 0 : w.GetInstanceID(),
            w != null && w.worldExists && !w.generatingWorld && !w.doingRegen, excluded,
            "1.0.0", "CuSave", SoloRoot());
    }
    internal static string SoloRoot() {
#if TESTING
        var path = Environment.GetEnvironmentVariable("CT_SP_SAVE_ROOT");
        if (!string.IsNullOrEmpty(path)) return path;
#endif
        return Path.Combine(Application.persistentDataPath, "sp_save");
    }
    public ISlotStore OpenMultiplayerStore(string root) {
        if (host == null || !string.Equals(Path.GetFullPath(root), Path.GetFullPath(Context().Root), StringComparison.OrdinalIgnoreCase)
            || Context().Role == SaveRole.Solo)
            throw new InvalidOperationException("A multiplayer slot root requires a live Coop context.");
        if (multiplayer != null && !string.Equals(multiplayerRoot, root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Profile changed without a restart.");
        multiplayerRoot = root;
        return multiplayer ??= new SaveSlotStore(root, true, Context);
    }
    internal ISlotStore Store(bool isSolo) => isSolo ? single.Store : host.GetMultiplayerStore();
    internal void Log(string text) => log?.Invoke(text);
    internal void Report(bool solo, string message, Exception ex) {
        Log(message + " " + ex);
        if (Context().Role != SaveRole.Dedicated) screen.ShowError(solo, message);
        host?.Report(message);
    }
    internal void NextFrame(Action action) {
        if (deferred != null) throw new InvalidOperationException("A slot action is queued.");
        queuedFrame = Time.frameCount;
        deferred = action;
    }
    public void Tick() {
        screen.Tick();
        single.Tick();
        if (deferred == null || queuedFrame == Time.frameCount) return;
        var action = deferred;
        deferred = null;
        action();
    }
}
