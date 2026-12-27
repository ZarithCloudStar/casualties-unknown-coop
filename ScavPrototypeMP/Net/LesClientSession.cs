using LiteEntitySystem;
using LiteEntitySystem.Transport;

namespace Together;

// A new manager needs its own baseline, including when reconnecting on the same transport.
internal sealed class LesClientSession {
    const byte BaselineSync = 3; // bundled LES InternalPackets.BaselineSync
    internal static bool IsBaseline(System.ReadOnlySpan<byte> packet, byte header) =>
        packet.Length >= 2 && packet[0] == header && packet[1] == BaselineSync;

    internal ClientEntityManager Manager { get; }
    internal bool HasBaseline { get; private set; }

    internal LesClientSession(EntityTypesMap types, AbstractNetPeer peer, byte header) {
        Manager = new ClientEntityManager(types, peer, header);
    }

    // null means the packet was dropped before entering LES. A complete diff can
    // immediately preload the next state, which requires the current state's tick.
    internal DeserializeResult? Receive(byte[] bytes) {
        if (bytes.Length < 2) return null;
        if (bytes[1] != BaselineSync)
            return HasBaseline ? Manager.Deserialize(bytes) : null;

        // LES can set its tickrate and allocate state before decompression succeeds.
        HasBaseline = false;
        var result = Manager.Deserialize(bytes);
        HasBaseline = result == DeserializeResult.Done;
        return result;
    }

    internal void Update() {
        if (HasBaseline) Manager.Update();
    }
}
