#if FULLGAME
using System;
using System.IO;
using UnityEngine;

namespace Together;

// At most one snapshot and one mod upload per recipient. Together they
// produce fewer messages per frame than the Steam reliable drain (8).
internal sealed class BulkSendWindow {
    internal const int SnapshotBurst = 5, ModBurst = 2;
    internal const float TotalSeconds = 600;
    readonly int burst;
    readonly double started;
    double progress;
    int frame = -1, sent;

    internal BulkSendWindow(int burst) {
        this.burst = burst;
        started = progress = Time.realtimeSinceStartupAsDouble;
    }

    internal static bool HasRoom(int queued, long pendingBytes) =>
        queued >= 0 && queued < 32 && pendingBytes >= 0 && pendingBytes < 256 * 1024;

    internal bool Ready(knetid id) {
        double now = Time.realtimeSinceStartupAsDouble;
        if (now - progress > 30 || now - started > TotalSeconds)
            throw new TimeoutException("Bulk transfer stalled or exceeded its deadline.");
        if (frame != Time.frameCount) { frame = Time.frameCount; sent = 0; }
        if (sent >= burst) return false;
        if (Net.Transport is TransportSteamworks steam) {
            if (steam.OwnerConnection?.IsBound(id) == true) {
                if (!steam.OwnerConnection.CanSendBulk) return false;
            } else {
                if (!steam.SteamIDToClientIDDict.TryGet(id, out var steamId))
                    throw new IOException("Steam recipient disconnected.");
                if (!TransferTransport.CanSendCheckpoint(steamId)) return false;
            }
        } else if (Net.Transport is TransportLiteNetLib direct) {
            if (!direct.ClientIdToPeerDict.TryGet(id, out var peer))
                throw new IOException("Direct recipient disconnected.");
            if (!HasRoom(peer.GetPacketsCountInReliableQueue(0, true), 0)) return false;
        } else throw new IOException("Bulk transfer has no server transport.");
        sent++;
        progress = now;
        return true;
    }
}
#endif
