using System;
using System.Collections.Generic;
using System.Reflection;
using LiteEntitySystem;
using LiteEntitySystem.Internal;
using LiteEntitySystem.Transport;
using Together;

static class Program {
    static int checks;
    static readonly bool BeforeBaseline = Environment.GetEnvironmentVariable("CT_TEST_PREBASELINE") == "1";
    static byte[] oldDiff;
    static readonly MethodInfo ServerTick = typeof(ServerEntityManager)
        .GetMethod("OnLogicTick", BindingFlags.Instance | BindingFlags.NonPublic);

    static void Check(bool result, string label) {
        if (!result) throw new InvalidOperationException(label);
        ++checks;
        Console.WriteLine("PASS " + label);
    }

    static byte[] SendBaseline(ServerEntityManager server, MemoryPeer wire) {
        for (int i = 0; i < 3 && wire.Reliable.Count == 0; i++) ServerTick.Invoke(server, null);
        byte[] payload = wire.Reliable.Dequeue();
        Check(payload.Length >= 2 && payload[1] == 3 && LesClientSession.IsBaseline(payload, 10) &&
              !LesClientSession.IsBaseline(payload, 11) && !LesClientSession.IsBaseline(payload.AsSpan(0, 1), 10),
              "real LES reliable baseline packet");
        return payload;
    }

    static void RejectDiff(byte[] bytes, int size, int offset, string expected) {
        try { LesStateValidation.Validate(bytes, size, offset, size - offset, 53); }
        catch (InvalidLesStateException ex) {
            Check(ex.Message.Contains(expected) && ex.Message.Contains("tick=53"), expected);
            return;
        }
        throw new InvalidOperationException("Accepted an invalid LES state: " + expected);
    }

    static void CheckStateValidation(ClientEntityManager manager) {
        LesStateValidation.Validate(Array.Empty<byte>(), 0, 0, 0, 53);
        LesStateValidation.Validate(new byte[] { 4, 0, 1, 0 }, 4, 0, 4, 53);
        LesStateValidation.Validate(new byte[] { 255, 5, 0, 1, 0, 255, 4, 0, 2, 0, 0 }, 10, 1, 9, 53);
        Check(true, "valid records and empty baseline diff sections remain accepted");
        RejectDiff(new byte[] { 0, 0, 1, 0 }, 4, 0, "length=0");
        RejectDiff(new byte[] { 3, 0, 1, 0 }, 4, 0, "length=3");
        RejectDiff(new byte[] { 5, 0, 1, 0, 0 }, 4, 0, "remaining=4");
        RejectDiff(new byte[] { 4, 0, 1 }, 3, 0, "truncated diff header");
        RejectDiff(new byte[] { 4, 0, 0, 0 }, 4, 0, "entity=0");
        RejectDiff(new byte[4], 4, 5, "invalid diff span");

        const BindingFlags fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var stateType = typeof(ClientEntityManager).Assembly.GetType("LiteEntitySystem.Internal.ServerStateData", true);
        var preload = stateType.GetMethod("PreloadRPCs", fields, null, new[] { typeof(int) }, null);
        var prefix = typeof(LesStateValidation).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static);
        Check(preload != null, "bundled LES contains the production pre-RPC patch target");
        var state = typeof(ClientEntityManager).GetField("_stateA", fields).GetValue(manager);
        var parameters = prefix.GetParameters();
        object[] arguments = new object[parameters.Length];
        for (int i = 0; i < parameters.Length; i++) {
            var field = stateType.GetField(parameters[i].Name.Substring(3), fields);
            Check(field?.FieldType == parameters[i].ParameterType, "prefix field binding " + parameters[i].Name);
            arguments[i] = field.GetValue(state);
        }
        prefix.Invoke(null, arguments);
        Check(true, "production prefix accepts a real decompressed LES baseline");

        // Mutate a detached buffer to exercise the production prefix without
        // feeding invalid state to the unpatched library or opening a socket.
        var baselineBytes = (byte[])arguments[0];
        int baselineSize = (int)arguments[1];
        var invalid = new byte[baselineSize + 4];
        Array.Copy(baselineBytes, invalid, baselineSize);
        invalid[baselineSize + 2] = 1;
        arguments[0] = invalid;
        arguments[1] = invalid.Length;
        arguments[3] = invalid.Length - (int)arguments[2];
        try { prefix.Invoke(null, arguments); }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidLesStateException) {
            Check(true, "production prefix rejects a completed state with zero-length diff");
            return;
        }
        throw new InvalidOperationException("The production LES prefix did not reject the invalid state.");
    }

    static void CheckBeforeBaseline(byte[] diff, byte[] baseline, Row distant) {
        var fresh = new LesClientSession(new Types(), new MemoryPeer(), 10);
        Check(diff[1] == 4 && fresh.Receive(diff) == null, "T07 drops a real final diff before LES preload");
        fresh.Update();
        Check(!fresh.HasBaseline && fresh.Manager.EntitiesCount == 0 && fresh.Manager.RawTargetServerTick == 0,
              "T07 no partial world or pending target");
        Check(fresh.Receive(baseline) == DeserializeResult.Done && fresh.HasBaseline &&
              fresh.Manager.GetEntityById<Row>(distant)?.Value.Value == 32,
              "T07 late baseline restores the expected entity");
        int count = fresh.Manager.EntitiesCount;
        Check(fresh.Receive(baseline) == DeserializeResult.Done && fresh.HasBaseline &&
              fresh.Manager.EntitiesCount == count, "T07 duplicate baseline preserves entity count");
        Check(fresh.Receive(diff) == DeserializeResult.Done &&
              fresh.Manager.RawTargetServerTick != fresh.Manager.RawServerTick,
              "T07 the same diff advances the target after baseline");
    }

    static void CheckDiff(int phase, int delay, int pause = -1, int churn = 0) {
        var wire = new MemoryPeer();
        var input = new MemoryPeer();
        var server = new ServerEntityManager(new Types(), 10, 30, ServerSendRate.EqualToFPS);
        var session = new LesClientSession(new Types(), input, 10);
        var client = session.Manager;
        var pawn = server.AddEntity<Row>(row => row.Value.Value = 17);
        var distant = server.AddEntity<Row>(row => row.Value.Value = 32);
        var retired = new List<EntitySharedReference>();
        Row changing = pause < 0 ? null : server.AddEntity<Row>();
        var player = server.AddPlayer(wire);
        server.AddController<Controller>(player,pawn);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var tick = typeof(EntityManager).GetField("_tick", flags);
        var clientTick = typeof(ClientEntityManager).GetMethod("OnLogicTick", flags);
        var sendInput = typeof(ClientEntityManager).GetMethod("SendBufferedInput", flags);
        var timer = typeof(ClientEntityManager).GetField("_remoteInterpolationTimer", flags);
        var pending = new Queue<(int due, byte[] bytes)>();
        var baseline = SendBaseline(server,wire);
        session.Receive(baseline);
        int diffs=0;
        int peak = 0, headers = 0;
        object Field(string name) => typeof(ClientEntityManager).GetField(name, flags).GetValue(client);
        for(int frame=1; frame<=64+churn; frame++) {
            tick.SetValue(server,(ushort)frame);
            if(pause>=0 && frame>=28 && (frame<28+churn || (frame>=44+churn && frame<52+churn))) {
                retired.Add(changing);
                changing.Destroy();
                changing = server.AddEntity<Row>(r => r.Value.Value=frame);
            }
            if(frame==16+phase) distant.Value.Value=123;
            ServerTick.Invoke(server,null);
            while(wire.Unreliable.Count>0) {
                var diff = wire.Unreliable.Dequeue();
                if (BeforeBaseline && oldDiff == null) {
                    oldDiff = diff;
                    CheckBeforeBaseline(diff, baseline, distant);
                }
                pending.Enqueue((frame+delay,diff));
                diffs++;
            }
            while(pending.Count>0 && pending.Peek().due<=frame)
                session.Receive(pending.Dequeue().bytes);
            if (BeforeBaseline && phase == 0 && delay == 0 && frame == 42) {
                ushort target = client.RawTargetServerTick;
                Check(target > 2 && session.Receive(oldDiff) == DeserializeResult.Done &&
                      client.RawTargetServerTick == target && session.HasBaseline,
                      "T07 LES ignores a stale diff after catch-up without losing the baseline");
            }
            if(frame>=28 && frame<28+(pause<0 ? 6 : pause)) continue; // force a small catch-up burst
            timer.SetValue(client,0.05f);
            session.Update();
            if(pause>=0) {
                // Drive the real buffered input channel across the pause. Finish
                // with a stable nonzero command so interpolation can converge.
                foreach (var controller in client.GetControllers<Controller>()) controller.Command(frame < 52+churn ? frame : 700);
                peak = Math.Max(peak,(int)Field("_entitiesToRemoveCount"));
                var h = Field("_storedInputHeaders");
                headers = (int)h.GetType().GetProperty("Count").GetValue(h);
            }
            clientTick.Invoke(client,null);
            tick.SetValue(client,(ushort)(client.Tick+1));
            sendInput.Invoke(client,null);
            while(input.Unreliable.Count>0) server.Deserialize(player,input.Unreliable.Dequeue());
        }
        if (pause>=0) {
            Check(pawn.Input.Value == 700 && client.GetEntityById<Row>(pawn).Input.Value == 700,
                  $"T06 buffered nonzero command converges after {pause} paused ticks");
            var ids = new HashSet<ushort>();
            foreach (var id in retired) ids.Add(id.Id);
            ids.Add(changing.Id);
            Console.WriteLine($"burst={pause} reused={retired.Count+1-ids.Count} removed={retired.Count} peakPending={peak} finalPending={Field("_entitiesToRemoveCount")} headers={headers} ack={Field("_lastReceivedInputTick")} tick={client.Tick} entities={client.EntitiesCount}/{server.EntitiesCount}");
            Check(headers <= 4 && (ushort)Field("_lastReceivedInputTick") >= client.Tick-6 &&
                  ids.Count < retired.Count+1 &&
                  !(bool)Field("_catchUpMissed") && (int)Field("_entitiesToRemoveCount")==0 &&
                  retired.TrueForAll(id=>client.GetEntityById<Row>(id)==null) &&
                  client.GetEntityById<Row>(changing)?.Value.Value==changing.Value.Value,
                  $"T06 no stale references after {pause} paused ticks");
        }
        Check(diffs>10 && client.GetEntityById<Row>(distant)?.Value.Value==123 &&
              client.GetEntityById<Row>(pawn)?.IsLocalControlled==true && client.EntitiesCount==server.EntitiesCount,
              $"LES one-shot phase={phase} delay={delay} after catch-up, packets={diffs}");
    }

    static void Main() {
        foreach (int burst in new[]{3,10,50}) {
            CheckDiff(0,0,0,burst);
            CheckDiff(0,0,burst,burst);
        }
        foreach (int delay in new[]{0,2,6})
            for(int phase=0;phase<4;phase++) CheckDiff(phase,delay);
        var wire = new MemoryPeer();
        var server = new ServerEntityManager(new Types(), 10, 30, ServerSendRate.EqualToFPS);
        var previousSession = new LesClientSession(new Types(), new MemoryPeer(), 10);
        var previous = previousSession.Manager;
        var local = server.AddEntity<Row>(row => row.Value.Value = 17);
        var carried = server.AddEntity<Row>(row => row.Value.Value = 32);
        var stale = server.AddEntity<Row>(row => row.Value.Value = -1);
        EntitySharedReference staleId = stale;
        var player = server.AddPlayer(wire);
        server.AddController<Controller>(player, local);
        byte[] oldBaseline = SendBaseline(server, wire);
        Check(previousSession.Receive(oldBaseline) == DeserializeResult.Done, "initial baseline applies");
        CheckStateValidation(previous);
        Check(previous.GetEntityById<Row>(staleId) != null, "old entity exists before reload");
        int expectedCount = previous.EntitiesCount - 1; // The old world's extra row must be absent.
        stale.Destroy();
        server.RequestFullBaseline(player);
        Check(previousSession.Receive(SendBaseline(server, wire)) == DeserializeResult.Done &&
            previous.GetEntityById<Row>(staleId) != null, "baseline alone leaves a missed deletion behind");

        if (BeforeBaseline) {
            var interrupted = new LesClientSession(new Types(), new MemoryPeer(), 10);
            Check(interrupted.Receive(oldBaseline[..^1]) == DeserializeResult.Error && !interrupted.HasBaseline,
                  "T07 truncated baseline cannot enable simulation");
            interrupted.Update();
            Check(interrupted.Receive(oldDiff) == null && interrupted.Manager.EntitiesCount == 0,
                  "T07 diff after failed baseline is dropped before disconnect");
        }

        // Each reconnect creates a new client manager and consumes a normal baseline.
        server.RemovePlayer(player);
        if (!local.IsDestroyed) local.Destroy();
        for (int i = 0; i < 2; i++) {
            var rejoinWire = new MemoryPeer();
            var rejoined = server.AddPlayer(rejoinWire);
            var session = new LesClientSession(new Types(), new MemoryPeer(), 10);
            var rejoinedClient = session.Manager;
            var restored = server.AddEntity<Row>(row => row.Value.Value = 17);
            server.AddController<Controller>(rejoined, restored);
            Check(!ReferenceEquals(rejoined, player), "ordinary rejoin has a fresh server connection instance");
            if (BeforeBaseline)
                Check(session.Receive(oldDiff) == null && !session.HasBaseline && rejoinedClient.EntitiesCount == 0,
                      "T07 rejoin drops old diff before its own baseline");
            Check(session.Receive(SendBaseline(server, rejoinWire)) == DeserializeResult.Done,
                "ordinary rejoin accepts the unwrapped LES baseline");
            Check(rejoinedClient.GetEntityById<Row>(staleId) == null &&
                rejoinedClient.GetEntityById<Row>(restored)?.IsLocalControlled == true &&
                rejoinedClient.GetEntityById<Row>(carried)?.Value.Value == 32 && rejoinedClient.EntitiesCount == expectedCount,
                "ordinary rejoin has the expected pawn and gear without stale or extra entities");
            server.RemovePlayer(rejoined);
            if (!restored.IsDestroyed) restored.Destroy();
        }
        Console.WriteLine($"LES reload: {checks} checks passed. No sockets.");
    }

    sealed class Row : PawnLogic {
        internal SyncVar<int> Value;
        internal SyncVar<int> Input;
        internal Row(EntityParams parameters) : base(parameters) { }
    }

    sealed class Controller : HumanControllerLogic<int, Row> {
        internal Controller(EntityParams parameters) : base(parameters) { }
        internal void Command(int value) => ModifyPendingInput() = value;
        protected override void BeforeControlledUpdate() {
            base.BeforeControlledUpdate();
            if (IsServer && ControlledEntity != null)
                ControlledEntity.Input.Value = CurrentInput;
        }
    }

    sealed class Types : EntityTypesMap {
        internal Types() {
            EntityClassInfo<Row>.ClassId = 2;
            RegisteredTypes.Add(typeof(Row), new RegisteredTypeInfo(2, "Row", e => new Row(e)));
            EntityClassInfo<Controller>.ClassId = 3;
            RegisteredTypes.Add(typeof(Controller), new RegisteredTypeInfo(3, "Controller", e => new Controller(e)));
            MaxId = 3;
        }
    }

    sealed class MemoryPeer : AbstractNetPeer {
        internal readonly Queue<byte[]> Reliable = new();
        public override void SendReliableOrdered(ReadOnlySpan<byte> data) => Reliable.Enqueue(data.ToArray());
        internal readonly Queue<byte[]> Unreliable = new();
        public override void SendUnreliable(ReadOnlySpan<byte> data) => Unreliable.Enqueue(data.ToArray());
        public override void TriggerSend() { }
        public override int GetMaxUnreliablePacketSize() => 1000;
    }
}
