using System;

namespace CuSave.Contracts;

[Flags]
public enum SaveCapabilities {
    None = 0, SinglePlayer = 1, Slots = 2, Modal = 4, TransferRollback = 8, DedicatedProfiles = 16,
    Required = SinglePlayer | Slots | Modal | TransferRollback | DedicatedProfiles
}
public enum SaveRole { Solo, Host, Client, Dedicated }
public enum SaveKind { Single, NextLayer, CurrentLayer, Transfer, DedicatedStop }
public enum SlotPage { SoloSave, SoloLoad, HostSave, HostLoad, Send, Receive }
public readonly struct SaveOperationId {
    public readonly Guid Value;
    public SaveOperationId(Guid value) => Value = value;
}
public readonly struct SaveContext {
    public readonly SaveRole Role;
    public readonly Guid SessionId;
    public readonly int WorldId;
    public readonly bool WorldReady, Preserve;
    public readonly string Version, Build, Root;
    public SaveContext(SaveRole role, Guid sessionId, int worldId, bool ready, bool preserve,
        string version, string build, string root) {
        Role = role; SessionId = sessionId; WorldId = worldId;
        WorldReady = ready; Preserve = preserve; Version = version; Build = build; Root = root;
    }
}
// Public field names are the schema-1 JSON wire names.
public sealed class SlotMeta {
    public string name, hostName, modVersion, buildTag, mode;
    public long savedAtUnix;
    public int layer, playerCount, schema = 1;
}
public sealed class SlotHead {
    public string generation;
    public SlotMeta meta;
}
public readonly struct SaveRequest {
    public readonly SaveOperationId Id;
    public readonly SaveKind Kind;
    public readonly SaveContext Context;
    public readonly int Slot;
    public readonly SlotMeta Metadata;
    public SaveRequest(SaveOperationId id, SaveKind kind, SaveContext context, int slot, SlotMeta metadata) {
        Id = id; Kind = kind; Context = context; Slot = slot; Metadata = metadata;
    }
}
public interface ISaveTransaction {
    SaveOperationId Id { get; }
    string DirectoryPath { get; }
    // The callback must vote once. Publication follows successful validation and return.
    void Commit();
    void Rollback();
}
public interface ISlotStore {
    string Working { get; }
    void ResetWorking();
    SlotHead Read(int slot);
    string Data(int slot);
    int ReadActive();
    void WriteActive(int slot);
    void Publish(SaveRequest request, Action<ISaveTransaction> writeAndValidate);
    void PrepareLoad(int slot, Action<string> validate);
    Action PublishTransfer(int slot, SlotMeta meta, string source, Action<string> validate);
    bool Migrate(Func<string, SlotMeta> readMeta, Action<string> validate);
}
public interface ISinglePlayerSlots {
    bool HasSave { get; }
    bool LoadPrepared { get; }
    bool Writing { get; }
    string ReadPath { get; }
    string WritePath { get; }
    void NewRun();
    void MenuStarted();
    bool BeforeLoadRun();
    bool BeforeExit();
    bool BeforeSaveGame();
    void SaveCurrentLayer();
    void RefreshPreview();
}
public interface ISlotPicker {
    bool IsOpen { get; }
    bool IsTransferOpen { get; }
    void Open(SlotPage page, Action<int,string> accept);
    void ShowError(bool single, string message);
    void Draw();
}
public interface ICuSaveService {
    int ApiMajor { get; }
    SaveCapabilities Capabilities { get; }
    ISinglePlayerSlots Single { get; }
    ISlotPicker Picker { get; }
    ISlotStore OpenMultiplayerStore(string root);
    void Tick();
}
public interface ICoopSaveHost {
    int ApiMajor { get; }
    SaveCapabilities Capabilities { get; }
    bool TryAttach(ICuSaveService service);
    SaveContext GetContext();
    ISlotStore GetMultiplayerStore();
    void Report(string message);
}
