using System;
using CuSave.Contracts;

namespace CuSave.Runtime;

internal static class SavePolicy {
    internal const int Api = 1;
    internal static bool Compatible(int version, SaveCapabilities caps) =>
        version == Api && (caps & SaveCapabilities.Required) == SaveCapabilities.Required;

    internal static bool CanWrite(SaveRequest request, SaveContext now) {
        var start = request.Context;
        if (start.SessionId == Guid.Empty || request.Slot < 1 || request.Slot > SaveSlotStore.Count) return false;
        if (start.SessionId != now.SessionId || start.WorldId != now.WorldId ||
            start.Role != now.Role || start.Preserve || now.Preserve ||
            !start.WorldReady || !now.WorldReady || request.Id.Value == Guid.Empty ||
            !string.Equals(start.Root, now.Root, StringComparison.OrdinalIgnoreCase)) return false;
        return request.Kind switch {
            SaveKind.Single => now.Role == SaveRole.Solo,
            SaveKind.NextLayer or SaveKind.CurrentLayer => now.Role == SaveRole.Host || now.Role == SaveRole.Dedicated,
            SaveKind.DedicatedStop => now.Role == SaveRole.Dedicated,
            _ => false // Transfers require PublishTransfer and an explicit rollback handle.
        };
    }
}

internal sealed class SaveTransaction : ISaveTransaction {
    enum State { Pending, Accepted, Rejected, Closed }
    State state;
    public SaveOperationId Id { get; }
    public string DirectoryPath { get; }
    internal SaveTransaction(SaveOperationId id, string path) { Id = id; DirectoryPath = path; }
    public void Commit() => Vote(State.Accepted);
    public void Rollback() => Vote(State.Rejected);
    void Vote(State target) {
        if (state != State.Pending) throw new InvalidOperationException("Save transaction already decided.");
        state = target;
    }
    internal void RequireCommit() {
        if (state != State.Accepted) throw new OperationCanceledException("No commit vote from the checkpoint writer.");
    }
    internal void Close() { state = State.Closed; }
}

// First use seals the provider. A plugin loaded during play must wait for restart.
internal sealed class ProviderSlot {
    ICuSaveService service;
    internal ICuSaveService Bound => service;
    internal bool Attach(ICuSaveService candidate, bool ready) {
        if (!ready || candidate == null || service != null ||
            !SavePolicy.Compatible(candidate.ApiMajor, candidate.Capabilities) ||
            candidate.Single == null || candidate.Picker == null) return false;
        service = candidate;
        return true;
    }
    internal ICuSaveService Get(Func<ICuSaveService> fallback) => service ??= fallback();
}
