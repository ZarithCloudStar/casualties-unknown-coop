#if FULLGAME
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static System.IO.Path;

namespace Together;

internal sealed class SlotMeta {
    public string name, hostName, modVersion, buildTag;
    public int layer, playerCount;
    public long savedAtUnix;
}
internal sealed class SlotHead {
    public string source, destination, player;
    public int slot;
    public SlotMeta meta;
    public string[] players;
    [JsonIgnore] internal SlotPreview preview;
}

// Display data only. Never serialize it into a manifest or restore an anchor
// just to populate the menu.
internal sealed class SlotPreview {
    internal readonly int Biome, Character, CharacterId, Distance;
    internal readonly string Duration;
    internal readonly bool Cheated;

    SlotPreview(JObject host) {
        Biome = host.Value<int>("biome");
        Character = host.Value<int>("character");
        CharacterId = host.Value<int>("cId");
        Duration = TimeSpan.FromSeconds(host.Value<float>("runTime")).ToString(@"hh\:mm\:ss");
        Distance = host.Value<int>("totalTraveled");
        Cheated = host.Value<bool>("cheatedSave");
    }

    internal static SlotPreview Read(string side) {
        foreach (string file in new[] { "save.sv", "host_save.sv" }) {
            try {
                SaveSlotStore.Regular(side);
                return new SlotPreview(SaveSlotStore.Check(Combine(side, file)));
            } catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
                or JsonException or OverflowException or FormatException or ArgumentException or InvalidCastException
                or InvalidOperationException) {
                // A damaged primary may still have a readable host backup.
            }
        }
        return null;
    }
}

// The sidecar is authoritative. Only multiplayer anchors belong under Root.
internal sealed class SaveSlotStore {
    internal readonly string LegacyRoot, Root, State;
    internal string Working => Combine(State, "session");
    internal SaveSlotStore(string root) {
        LegacyRoot = root;
        State = EnsureFolder(root, ".coop4");
        Root = EnsureFolder(EnsureFolder(root, "mp_save"), "coop4");
        using (Gate()) Recover();
        new LegacyMigration(this, null).SeparateRootSaves();
    }
    internal static string EnsureFolder(string parent, string name) {
        string path = Combine(parent, name);
        Directory.CreateDirectory(path);
        Regular(path);
        return path;
    }
    internal static void Regular(string path) {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("拒绝链接路径 " + path);
    }
    internal static string CleanName(string name) => string.IsNullOrWhiteSpace(name) ? "多人存档" : name.Trim();
    internal static string Hash(string path) {
        using var sha = SHA256.Create();
        using var file = File.OpenRead(path);
        return BitConverter.ToString(sha.ComputeHash(file));
    }
    internal static JObject Check(string file) {
        Regular(file);
        using var input = File.OpenRead(file);
        using var zip = new GZipStream(input, CompressionMode.Decompress);
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = zip.Read(buffer, 0, buffer.Length)) > 0) {
            if (data.Length + read > 32 * 1024 * 1024) throw new InvalidDataException("角色存档过大 " + file);
            data.Write(buffer, 0, read);
        }
        data.Position = 0;
        using var reader = new StreamReader(data, Encoding.ASCII);
        var j = JObject.Parse(reader.ReadToEnd());
        void Require(string key, JTokenType type) {
            if (j[key] == null) throw new InvalidDataException($"{file} / {key} 缺失");
            if (j[key].Type != type)
                throw new InvalidDataException($"{file} / {key} 类型错误，需要 {type}，实际为 {j[key].Type}");
        }
        foreach (string key in "biome character cId cAge cVer cHeight totalTraveled caloriesConsumed endlessLoops".Split(' ')) {
            Require(key, JTokenType.Integer);
            if (!int.TryParse(j[key].ToString(), out _)) throw new InvalidDataException($"{file} / {key} 超出 Int32 范围");
        }
        foreach (string key in "runTime lootRarity trapRarity".Split(' ')) {
            if (j[key]?.Type != JTokenType.Integer) Require(key, JTokenType.Float);
            if (!float.IsFinite(j.Value<float>(key))) throw new InvalidDataException($"{file} / {key} 不是有限数值");
        }
        foreach (string key in "limbs items itemComponents limbComponents runSettings lastHappiness".Split(' '))
            Require(key, JTokenType.Array);
        foreach (string key in new[] { "body", "bodyComponents", "savedRecipeData" }) Require(key, JTokenType.Object);
        if (!(j["savedRecipeData"]["saved"] is JArray)) throw new InvalidDataException(file + " / savedRecipeData.saved 缺失或不是数组");
        foreach (string key in new[] { "isMercRun", "cheatedSave" }) Require(key, JTokenType.Boolean);
        if (j["itemComponents"].Count() < j["items"].Count()) throw new InvalidDataException(file + " / itemComponents 数量不足");
        if (j["limbComponents"].Count() < j["limbs"].Count()) throw new InvalidDataException(file + " / limbComponents 数量不足");
        return j;
    }
    internal static bool Player(string dir) => GetFileName(dir).StartsWith("STEAM_") || GetFileName(dir).StartsWith("NAME_");
    internal static void Copy(string src, string dst, bool payload = false, string excludeDirectory = null) {
        Regular(src);
        Directory.CreateDirectory(dst);
        foreach (string file in Directory.GetFiles(src)) {
            string name = GetFileName(file);
            if (payload && !(name == "save.sv" || name == "mp_rules.json" || name == "character_choices.txt" ||
                name == "ending_flow.json" || name == "qol_worldgen_state.txt" || name.StartsWith("world_") || name.EndsWith(".bin"))) continue;
            Regular(file);
            string target = Combine(dst, name);
            File.Copy(file, target);
            if (Hash(file) != Hash(target)) throw new IOException("备份校验失败 " + file);
        }
        foreach (var dir in Directory.GetDirectories(src))
            if (!string.Equals(GetFileName(dir), excludeDirectory, StringComparison.OrdinalIgnoreCase) && (!payload || Player(dir))) {
                Regular(dir);
                // Old failed first saves left empty player folders. Only skip
                // genuinely empty folders, never a damaged checkpoint.
                if (payload && !Directory.EnumerateFileSystemEntries(dir).Any()) continue;
                Copy(dir, Combine(dst, GetFileName(dir)));
            }
    }
    internal static void Json(string path, object value) {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, Formatting.Indented));
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush(true);
    }
    internal static void ValidatePayload(string side, SlotHead head, Action<string> validate) {
        string host = Combine(side, "save.sv");
        head.meta.layer = Check(host).Value<int>("biome");
        head.players = Directory.GetDirectories(side).Where(Player).Select(GetFileName).ToArray();
        foreach (string id in head.players) {
            string file = Combine(side, id, "save.sv");
            try { Check(file); }
            catch (Exception e) when (e is InvalidDataException or JsonException) {
                if (e.Message.StartsWith(file, StringComparison.Ordinal)) throw;
                throw new InvalidDataException(file + " / " + e.Message, e);
            }
        }
        var rules = JObject.Parse(File.ReadAllText(Combine(side, "mp_rules.json")));
        if (rules["LEVEL"]?.Type != JTokenType.Boolean) throw new InvalidDataException("mp_rules.json / LEVEL 缺失或不是布尔值");
        if (!(rules["PLRPOS"] is JObject)) throw new InvalidDataException("mp_rules.json / PLRPOS 缺失或不是对象");
        if (rules["SAVEID"] == null) throw new InvalidDataException("mp_rules.json / SAVEID 缺失");
        head.meta.modVersion ??= rules.Value<string>("MPVERSION");
        if (head.meta.playerCount <= 0) head.meta.playerCount = Math.Max(1, head.players.Length);
        if (File.Exists(Combine(side,"ending_flow.json"))) JToken.Parse(File.ReadAllText(Combine(side,"ending_flow.json")));
        validate(side);
    }
    internal static void Seal(string side, SlotHead head, Action<string> validate) {
        ValidatePayload(side,head,validate);
        WriteManifest(side,head);
    }
    internal static void WriteManifest(string side, SlotHead head) {
        string host = Combine(side, "save.sv");
        File.Copy(host, Combine(side, "host_save.sv"));
        if (Hash(host) != Hash(Combine(side,"host_save.sv"))) throw new IOException("主机备份校验失败");
        Json(Combine(side, "manifest.json"), head);
    }
    internal static SlotHead ReadHead(string dir) {
        Regular(dir);
        string manifest = Combine(dir, "manifest.json");
        if (!File.Exists(manifest)) return null;
        Regular(manifest);
        var head = JsonConvert.DeserializeObject<SlotHead>(File.ReadAllText(manifest));
        return head?.meta != null && head.slot > 0 && head.destination == ChangeExtension(GetFileName(dir), ".sv") ? head : null;
    }
    internal IEnumerable<SlotHead> Heads {
        get {
            foreach (string dir in Directory.GetDirectories(Root, "coop4-*.coop")) {
                SlotHead head;
                try {
                    head = ReadHead(dir);
                    if (head == null) continue;
                } catch (Exception e) when (e is JsonException || e is IOException) { continue; }
                yield return head;
            }
        }
    }
    // Early Coop4 imports omitted display fields. Fill them only when opening the
    // picker, without rewriting the original manifest or adding I/O to HasSave.
    internal IEnumerable<SlotHead> MenuHeads() {
        foreach (var head in Heads) {
            string side = Combine(Root, ChangeExtension(head.destination, ".coop"));
            head.preview = SlotPreview.Read(side);
            if (string.IsNullOrWhiteSpace(head.meta.modVersion)) {
                try {
                    var path = Combine(side, "mp_rules.json");
                    Regular(path);
                    head.meta.modVersion = JObject.Parse(File.ReadAllText(path)).Value<string>("MPVERSION");
                } catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException) { }
            }
            yield return head;
        }
    }
    internal int[] Ids => Heads.Select(h => h.slot).OrderBy(i => i).ToArray();
    internal int Next => Ids.DefaultIfEmpty().Max() + 1;
    internal SlotHead Read(int slot) => Heads.SingleOrDefault(h => h.slot == slot);
    internal string Data(int slot) => ChangeExtension(Combine(Root, Read(slot).destination), ".coop");
    FileStream Gate() => new FileStream(Combine(State, "migration.lock"), FileMode.OpenOrCreate,
        FileAccess.Write, FileShare.None);

    string Journal => Combine(State, "publication.json");
    string OldWorking => Combine(State, "session.previous");
    sealed class Publication {
        public string id, previous, digest;
        public int slot;
        public bool undo;
    }

    static void FlushFile(string path) {
        Regular(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
        stream.Flush(true);
    }

    // Include every attachment, not just the anchor. Recovery cannot rely on
    // a live Unity world to revalidate terrain and player state after restart.
    static string Digest(string folder, bool flush) {
        var entries = new List<string>();
        void Visit(string dir) {
            Regular(dir);
            foreach (var file in Directory.GetFiles(dir)) {
                Regular(file);
                if (flush) FlushFile(file);
                entries.Add(file.Substring(folder.Length) + ":" + Hash(file));
            }
            foreach (var sub in Directory.GetDirectories(dir)) Visit(sub);
        }
        Visit(folder);
        entries.Sort(StringComparer.Ordinal);
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", entries))));
    }

    void Begin(Publication op) {
        string temp = Journal + "." + Guid.NewGuid().ToString("N");
        Json(temp, op);
        File.Move(temp, Journal);
    }

    void Recover() {
        if (!Directory.Exists(Working) && Directory.Exists(OldWorking)) {
            Regular(OldWorking);
            Directory.Move(OldWorking, Working);
        }
        if (!File.Exists(Journal)) {
            // A pre-journal build could die between archiving the old side
            // and installing its replacement. Only consider a matching
            // sealed stage with its still-pending anchor, never a lone backup.
            foreach (string temp in Directory.GetFiles(State, "coop4-*.tmp")) {
                string stagePath = ChangeExtension(temp, null);
                string backup = stagePath + ".previous";
                if (!Directory.Exists(backup) || !Directory.Exists(stagePath)) continue;
                string manifest = Combine(backup, "manifest.json");
                Regular(backup);
                Regular(manifest);
                var old = JsonConvert.DeserializeObject<SlotHead>(File.ReadAllText(manifest));
                var name = old?.destination;
                if (name == null || GetFileName(name) != name || !name.StartsWith("coop4-", StringComparison.Ordinal)
                    || !name.EndsWith(".sv", StringComparison.Ordinal) || old.slot <= 0 || Read(old.slot) != null) continue;
                string id = GetFileName(stagePath);
                if (!Guid.TryParseExact(id.Substring(6), "N", out _)) continue;
                Check(Combine(backup, "host_save.sv"));
                var recovery = new Publication { id = id, slot = old.slot, previous = name, undo = true };
                Begin(recovery);
                Rollback(recovery);
            }
            return;
        }
        Regular(Journal);
        var op = JsonConvert.DeserializeObject<Publication>(File.ReadAllText(Journal));
        if (op?.id == null || !op.id.StartsWith("coop4-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(op.id.Substring(6), "N", out _) || op.slot <= 0 ||
            (op.previous != null && (GetFileName(op.previous) != op.previous ||
                !op.previous.StartsWith("coop4-", StringComparison.Ordinal) || !op.previous.EndsWith(".sv", StringComparison.Ordinal))))
            throw new InvalidDataException("Invalid slot publication journal.");

        string stage = Combine(State, op.id), side = Combine(Root, op.id + ".coop");
        string anchor = ChangeExtension(side, ".sv");
        // A first save has no older generation to restore. Finish its sealed stage.
        if (!op.undo && op.previous == null && !Directory.Exists(side) && Directory.Exists(stage)
            && Digest(stage, false) == op.digest) Directory.Move(stage, side);
        if (!op.undo && Directory.Exists(side) && Digest(side, false) == op.digest &&
            ReadHead(side)?.slot == op.slot) {
            RestoreAnchor(side);
            if (Hash(anchor) == Hash(Combine(side, "host_save.sv"))) {
                File.Delete(Journal);
                return;
            }
        }
        Rollback(op);
    }

    void Rollback(Publication op) {
        string stage = Combine(State, op.id), side = Combine(Root, op.id + ".coop");
        string anchor = ChangeExtension(side, ".sv"), archived = stage + ".previous";
        // Keep the new files out of enumeration, including on an interrupted undo.
        if (File.Exists(anchor)) File.Move(anchor, stage + ".withdrawn.sv");
        if (Directory.Exists(side)) Directory.Move(side, stage);
        if (op.previous != null) {
            string old = Combine(Root, op.previous);
            string data = ChangeExtension(old, ".coop");
            if (Directory.Exists(archived)) Directory.Move(archived, data);
            if (File.Exists(archived + ".sv")) File.Move(archived + ".sv", old);
            if (ReadHead(data)?.slot != op.slot) throw new IOException("Previous slot unavailable.");
            RestoreAnchor(data);
        }
        File.Delete(Journal);
    }

    internal void ResetWorking() {
        using var gate = Gate();
        Recover();
        if (Directory.Exists(Working)) { Regular(Working); Directory.Delete(Working, true); }
        Directory.CreateDirectory(Working);
    }
    void RestoreAnchor(string side) {
        string target = ChangeExtension(side, ".sv");
        if (File.Exists(target)) return;
        string temp = Combine(State, Guid.NewGuid().ToString("N"));
        try {
            string backup = Combine(side, "host_save.sv");
            Regular(backup);
            File.Copy(backup, temp);
            Check(temp);
            FlushFile(temp);
            File.Move(temp, target);
        } finally { File.Delete(temp); }
    }
    internal void Restore(int slot) {
        using var gate = Gate();
        Recover();
        RestoreAnchor(Data(slot));
    }
    internal void PrepareLoad(int slot, Action<string> validate) {
        using var gate = Gate();
        Recover();
        string side = Data(slot);
        Check(Combine(side, "save.sv"));
        foreach (string dir in Directory.GetDirectories(side).Where(Player)) {
            Regular(dir);
            if (!Directory.EnumerateFileSystemEntries(dir).Any() &&
                !(ReadHead(side)?.players?.Contains(GetFileName(dir)) ?? false)) continue;
            Check(Combine(dir,"save.sv"));
        }
        validate(side);
        RestoreAnchor(side);
        string next = Combine(State, "load-" + Guid.NewGuid().ToString("N"));
        try {
            Copy(side, next, true);
            validate(next);
            if (Directory.Exists(OldWorking)) { Regular(OldWorking); Directory.Delete(OldWorking, true); }
            if (Directory.Exists(Working)) { Regular(Working); Directory.Move(Working, OldWorking); }
            try { Directory.Move(next, Working); }
            catch { Recover(); throw; }
        } finally {
            if (Directory.Exists(next)) Directory.Delete(next, true);
        }
    }

    internal Action PublishTransfer(int slot, SlotMeta meta, string source, Action<string> validate) =>
        Publish(slot, meta, source, validate);

    internal Action Publish(int slot, SlotMeta meta, string source, Action<string> write) {
        using var gate = Gate();
        Recover();
        if (slot <= 0) throw new ArgumentOutOfRangeException(nameof(slot));
        string id = "coop4-" + Guid.NewGuid().ToString("N");
        string stage = Combine(State, id);
        string side = Combine(Root, id + ".coop"), anchor = ChangeExtension(side, ".sv");
        var old = Read(slot);
        var op = new Publication { id = id, slot = slot, previous = old?.destination };
        string archived = stage + ".previous";
        Directory.CreateDirectory(stage);
        try {
            if (Directory.Exists(source)) Copy(source, stage, true);
            write(stage);
            Seal(stage, new SlotHead { slot = slot, meta = meta, source = "Coop", player = meta.hostName, destination = id + ".sv" }, _ => {});
            File.Copy(Combine(stage, "host_save.sv"), stage + ".tmp");
            Check(stage + ".tmp");
            FlushFile(stage + ".tmp");
            op.digest = Digest(stage, true);
            Begin(op);
            try {
                if (old != null) {
                    string previous = Combine(Root, old.destination);
                    string data = ChangeExtension(previous, ".coop");
                    if (File.Exists(previous) && Hash(previous) == Hash(Combine(data, "host_save.sv")))
                        File.Move(previous, archived + ".sv");
                    Directory.Move(data, archived);
                }
                Directory.Move(stage, side);
                File.Move(stage + ".tmp", anchor);
                File.Delete(Journal);
            } catch { Rollback(op); throw; }
        } finally {
            if (!File.Exists(Journal)) {
                if (File.Exists(stage + ".tmp")) File.Delete(stage + ".tmp");
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
            }
        }

        // Host transfer can undo after PrepareLoad releases the lock. Never
        // revert over a newer publication or collect a live rollback target.
        return () => {
            using var undoGate = Gate();
            Recover();
            if (Read(slot)?.destination != id + ".sv") throw new IOException("Slot has changed since transfer.");
            op.undo = true;
            Begin(op);
            Rollback(op);
        };
    }
}
#endif
