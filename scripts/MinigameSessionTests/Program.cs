using System;
using System.Collections.Generic;
using System.Linq;
using knetid = System.UInt16;

public class GameObject {
    public GameObject transform => this;
    public float position => 0;
}
public struct AnyObjectNetId { public int value; }
public struct SyncVar<T> { public T Value; }
public class BasePlayer {
    public bool IsDestroyed, IsRemoved;
    public SyncVar<byte> MinigameTypeId;
    public SyncVar<ushort> MinigameSessionId;
    public SyncVar<AnyObjectNetId> MinigameTargetObjectId;
}
public class ScavPlayer {
    public BasePlayer BasePlayer = new();
    public ushort playerId;
    public float pos;
    public object minigame_currentItem;
    public string MinigameType => "test";
    public void Server_DoAlertSingle(string text) {}
    /*player*/
}
static class DebugHelp {
    internal static bool _DEV_VISUALISE_NET_EVENTS => false;
    internal static void OnNetEvent(float position, string text) {}
}
static class KM { internal static bool DistanceCheck(float a, float b, float d) => Math.Abs(a-b) <= d; }
static class Lang { internal static string MarkMsgAsLocaleKey(string text) => text; }
enum DeliveryMethod { ReliableOrdered }
enum NetmsgId { CLIENT_MinigameForceEnd }
class NetDataWriter { public void Put(ushort id) {} }
static class Net {
    public static bool IsServer = true;
    public const ushort SERVER_CLIENTID = 0;
    public static readonly List<ushort> sent = new();
    public static NetDataWriter CreateWriter(NetmsgId id) => new();
    public static void Server_SendToClients(DeliveryMethod d, NetDataWriter w, IEnumerable<ushort> clientIds)
        => sent.AddRange(clientIds);
}
static class Multiplayer {
    public static class rules { public static int MinigameMaxPlayers => 4; }
    public static void Server_SendSimpleMessageToOneClient(byte msg, ushort player, ushort id, bool reliable)
        => Net.sent.Add(player);
}
public class SessionTest {
    static readonly List<MinigameSession> active_sessions = new();
    static ushort idcounter;
    static void Note(string text) {}
    /*manager*/
    class CountingSession : MinigameSession {
        public int ticks, releases;
        internal override void OnDisconnect(ScavPlayer p) => releases++;
        public override void FixedUpdate() => ticks++;
    }
    static CountingSession Join(ScavPlayer p, GameObject obj) {
        p.minigame_current_type = 1;
        var s = Server_GetSessionForObject<CountingSession>(obj, 1, p);
        p.minigame_session = s.session_id;
        return (CountingSession)s;
    }
    static void Check(bool ok, string label) {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    public static void Run() {
        var manager = new SessionTest();
        var player = new ScavPlayer { playerId = 6, pos = 100 };
        var s = Join(player, new GameObject());
        player.BasePlayer = null;
        int errors = 0;
        for (int i = 0; i < 1374; i++) {
            try { manager.FixedUpdate(); }
            catch (NullReferenceException) { errors++; }
        }
        Check(errors == 0, $"1374 ticks, NRE count = {errors}");
        Check(active_sessions.Count == 0 && s.ticks == 0 && !player.IsInMinigame, "empty stale session retired");
        Server_ForceEndMinigameForPlayer(player);
        Server_ForceEndMinigameForPlayer(null);
        Check(Net.sent.Count == 0 && player.minigame_session == 0, "no sends or sync access on late force-end");

        var survivor = new ScavPlayer { playerId = 1 };
        var peer = new ScavPlayer { playerId = 6 };
        var target = new GameObject();
        s = Join(survivor, target);
        Check(Join(peer, target) == s && GetSessionThisPlayerIsInvolvedIn(peer) == s, "normal shared start");
        // Disconnect before LES teardown. A repeat cleanup must also be harmless.
        Server_ForgetPlayer(6);
        Server_ForgetPlayer(6);
        peer.BasePlayer = null;
        manager.FixedUpdate();
        Check(s.involved_players.SetEquals(new[] { survivor }) &&
            s.all_players_that_ever_were_involved.SetEquals(new[] { survivor }) &&
            s.ticks == 1 && s.releases == 1 && Net.sent.Count == 0, "disconnect releases only peer state");

        var replacement = new ScavPlayer { playerId = 6 };
        Join(replacement, target);
        Server_PlayerExitedMinigame(peer);
        Check(GetSessionThisPlayerIsInvolvedIn(replacement) == s && s.involved_players.Count == 2,
            "reused id survives old component exit");
        replacement.minigame_currentItem = new object();
        replacement.minigame_targetobject = new AnyObjectNetId { value = 4 };
        Server_PlayerExitedMinigame(replacement);
        Check(!replacement.IsInMinigame && replacement.minigame_currentItem == null &&
            replacement.minigame_targetobject.value == 0 && survivor.IsInMinigame && Net.sent.Count == 0,
            "normal exit resets state without forcing peers");
        Server_ForgetPlayer(6);
        Check(s.releases == 2, "disconnect after normal exit clears historical references");

        var kicked = new ScavPlayer { playerId = 7 };
        var solo = Join(kicked, new GameObject());
        kicked.BasePlayer = null;
        Server_ForgetPlayer(7);
        Check(!active_sessions.Contains(solo) && solo.involved_players.Count == 0 && solo.releases == 1,
            "kick cleanup after entity teardown removes solo session immediately");

        var far = new ScavPlayer { playerId = 8, pos = 100 };
        Join(far, target);
        s.involved_players.Add(null);
        manager.FixedUpdate();
        Check(!far.IsInMinigame && s.involved_players.SetEquals(new[] { survivor }) &&
            Net.sent.SequenceEqual(new ushort[] { 8 }) && s.ticks == 2, "distance force-end only targets distant peer");

        var lost = new ScavPlayer { playerId = 9 };
        Join(lost, target);
        lost.BasePlayer.IsDestroyed = true;
        s.object_required = true;
        s.obj = null;
        var other = Join(new ScavPlayer { playerId = 10 }, new GameObject());
        manager.FixedUpdate();
        manager.FixedUpdate();
        manager.CleanUnusedSessions();
        Check(s.minigame_ended && !active_sessions.Contains(s) && Net.sent.SequenceEqual(new ushort[] { 8, 1 })
            && other.ticks == 2, "lost target ends once, other session keeps ticking");
        Server_EndMinigame(other, true);
        Check(active_sessions.Count == 0 && Net.sent.SequenceEqual(new ushort[] { 8, 1, 10 }),
            "normal completion sends to live player and removes session");
        var last = new ScavPlayer { playerId = 11 };
        Join(last, new GameObject());
        Server_PlayerExitedMinigame(last);
        manager.CleanUnusedSessions();
        Check(active_sessions.Count == 0 && Net.sent.Count == 3, "last normal exit cleaned up");
    }
}
