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
        using var reader = new StreamReader(zip, Encoding.ASCII);
        var buffer = new char[8192];
        var json = new StringBuilder();
        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0) {
            if (json.Length + read > 64 * 1024 * 1024) throw new InvalidDataException("角色存档过大 " + file);
            json.Append(buffer, 0, read);
        }
        var j = JObject.Parse(json.ToString());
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
            if (!string.Equals(GetFileName(dir), excludeDirectory, StringComparison.OrdinalIgnoreCase) && (!payload || Player(dir)))
                Copy(dir, Combine(dst, GetFileName(dir)));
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
    internal void ResetWorking() {
        if (Directory.Exists(Working)) { Regular(Working); Directory.Delete(Working, true); }
        Directory.CreateDirectory(Working);
    }
    internal void Restore(int slot) {
        string side = Data(slot), target = ChangeExtension(side, ".sv");
        if (File.Exists(target)) return;
        string temp = Combine(State, Guid.NewGuid().ToString("N"));
        try {
            File.Copy(Combine(side, "host_save.sv"), temp);
            Check(temp);
            File.Move(temp, target);
        } finally { File.Delete(temp); }
    }
    internal void PrepareLoad(int slot, Action<string> validate) {
        string side = Data(slot);
        Check(Combine(side, "save.sv"));
        foreach (string dir in Directory.GetDirectories(side).Where(Player)) {
            Regular(dir);
            Check(Combine(dir,"save.sv"));
        }
        validate(side);
        Restore(slot);
        ResetWorking();
        Copy(side, Working, true);
        validate(Working);
    }
    internal Action PublishTransfer(int slot, SlotMeta meta, string source, Action<string> validate) =>
        Publish(slot, meta, source, validate);

    internal Action Publish(int slot, SlotMeta meta, string source, Action<string> write) {
        string id = "coop4-" + Guid.NewGuid().ToString("N");
        string stage = Combine(State, id);
        string side = Combine(Root, id + ".coop"), anchor = ChangeExtension(side, ".sv");
        var old = Read(slot);
        string previous = old == null ? null : Combine(Root, old.destination);
        string archived = Combine(State, id + ".previous");
        Directory.CreateDirectory(stage);
        bool moved = false, published = false;
        void Undo() {
            if (published) File.Delete(anchor);
            if (moved) Directory.Move(side, stage);
            if (Directory.Exists(archived)) Directory.Move(archived, ChangeExtension(previous, ".coop"));
            if (File.Exists(archived + ".sv")) File.Move(archived + ".sv", previous);
        }
        try {
            if (Directory.Exists(source)) Copy(source, stage, true);
            write(stage);
            Seal(stage, new SlotHead { slot = slot, meta = meta, source = "Coop", player = meta.hostName, destination = id + ".sv" }, _ => {});
            File.Copy(Combine(stage, "host_save.sv"), stage + ".tmp");
            Check(stage + ".tmp");
            if (previous != null) {
                if (File.Exists(previous) && Hash(previous) == Hash(Combine(Data(slot),"host_save.sv")))
                    File.Move(previous, archived + ".sv");
                Directory.Move(Data(slot), archived);
            }
            Directory.Move(stage, side);
            moved = true;
            File.Move(stage + ".tmp", anchor);
            published = true;
            return Undo;
        } catch { Undo(); throw; }
        finally {
            if (File.Exists(stage + ".tmp")) File.Delete(stage + ".tmp");
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }
}
#endif
