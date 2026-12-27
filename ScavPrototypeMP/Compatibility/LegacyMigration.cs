#if FULLGAME
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static System.IO.Path;
using static Together.SaveSlotStore;

namespace Together;

internal sealed class LegacyMigration {
    readonly SaveSlotStore store;
    readonly string root, pending, done;
    readonly Action<string> validate;
    internal volatile string Step;
    internal string Report { get; private set; }
    internal string FirstFailure { get; private set; }
    internal LegacyMigration(SaveSlotStore store, Action<string> validate) {
        this.store = store;
        this.validate = validate;
        root = store.LegacyRoot;
        pending = Combine(store.State, "pending");
        done = Combine(store.State, "migration.json");
    }
    FileStream Lock() => new FileStream(Combine(store.State,"migration.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);

    // Run before the first vanilla scan, even for profiles with a completed import.
    // An older plan owns its files until recovery, including any half-published pair.
    internal void SeparateRootSaves() {
        using var gate = Lock();
        Recover();
        string journal = Combine(store.State, "relocate.json");
        if (File.Exists(journal)) FinishRelocation(journal);

        var sides = Directory.GetDirectories(root, "coop4-*.coop");
        var ids = sides.Length == 0 ? new HashSet<int>() : new HashSet<int>(store.Ids);
        foreach (string side in sides.OrderBy(x => x)) {
            Regular(side);
            SlotHead head = null;
            try { head = ReadHead(side); } catch (JsonException) { } // Preserve unreadable directories too.
            string name = GetFileName(side);
            string dest = Combine(store.Root, name);
            bool rename = Directory.Exists(dest) || File.Exists(dest) || File.Exists(ChangeExtension(dest, ".sv"));
            int slot = head?.slot ?? 0;
            if (head != null && !ids.Add(slot)) {
                slot = 1;
                while (!ids.Add(slot)) slot++;
            }
            if (!rename && slot == (head?.slot ?? 0)) {
                // A restart between the two moves picks up the loose anchor below.
                Directory.Move(side, dest);
                continue;
            }
            string target = rename ? "coop4-" + Guid.NewGuid().ToString("N") + ".coop" : name;
            string temp = journal + "." + Guid.NewGuid().ToString("N");
            Json(temp, new { name, target, slot });
            File.Move(temp, journal);
            FinishRelocation(journal);
        }

        var anchors = Directory.GetFiles(root, "coop4-*.sv");
        if (anchors.Length == 0) return;
        // Coop4 also used the coop4- prefix for imported *single-player* saves.
        var solo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(done)) {
            var records = JObject.Parse(File.ReadAllText(done))["records"] as JArray;
            if (records != null) foreach (var record in records)
                if (record.Value<string>("player") == "solo") solo.Add(record.Value<string>("destination"));
        }
        foreach (string file in anchors) {
            string name = GetFileName(file);
            if (solo.Contains(name)) continue;
            Regular(file);
            string folder = name.StartsWith("coop4-player-", StringComparison.OrdinalIgnoreCase)
                ? EnsureFolder(store.Root, "legacy-exports") : store.Root;
            string target = Combine(folder, name);
            if (File.Exists(target) || Directory.Exists(target))
                target = Combine(folder, GetFileNameWithoutExtension(name) + "-" + Guid.NewGuid().ToString("N") + ".sv");
            File.Move(file, target);
        }
    }

    // Only colliding names/slot numbers require a journal. Keep the original
    // manifest when rebinding the incoming pair and never replace a resident save.
    void FinishRelocation(string journal) {
        Regular(journal);
        var plan = JObject.Parse(File.ReadAllText(journal));
        string name = plan.Value<string>("name"), target = plan.Value<string>("target");
        int slot = plan.Value<int>("slot");
        foreach (string file in new[] { name, target })
            if (string.IsNullOrEmpty(file) || file != GetFileName(file) || file.IndexOfAny(GetInvalidFileNameChars()) >= 0 ||
                !file.StartsWith("coop4-", StringComparison.OrdinalIgnoreCase) || !file.EndsWith(".coop", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(journal);
        string source = Combine(root, name), dest = Combine(store.Root, target);
        if (Directory.Exists(source)) {
            Regular(source);
            Directory.Move(source, dest);
        }
        Regular(dest);
        if (slot > 0) {
            string manifest = Combine(dest, "manifest.json");
            Regular(manifest);
            var data = JObject.Parse(File.ReadAllText(manifest));
            if (data.Value<int>("slot") != slot || data.Value<string>("destination") != ChangeExtension(target, ".sv")) {
                data["slot"] = slot;
                data["destination"] = ChangeExtension(target, ".sv");
                string temp = Combine(store.State, Guid.NewGuid().ToString("N"));
                Json(temp, data);
                AtomicCheckpoint.Replace(temp, manifest, temp + ".original.json");
            }
        }
        string anchor = ChangeExtension(source, ".sv");
        if (File.Exists(anchor)) {
            Regular(anchor);
            File.Move(anchor, ChangeExtension(dest, ".sv"));
        }
        File.Delete(journal);
    }

    internal bool Needed => !File.Exists(done) && (Directory.Exists(pending) ||
        new[] {"sp_save","mp_save"}.Any(name => {
            var path = Combine(root, name);
            return File.Exists(Combine(path,"save.sv")) || File.Exists(Combine(path,"_session","save.sv"))
                || (Directory.Exists(Combine(path,"slots")) && Directory.GetDirectories(Combine(path,"slots"),"slot*").Any(d =>
                    File.Exists(Combine(d,"current.json")) || Directory.GetDirectories(d).Any(g => File.Exists(Combine(g,"save.sv")))));
        }));
    // Only source data errors are local to a candidate. Disk, permissions,
    // backup integrity and publication failures must abort the transaction.
    static bool BadData(Exception e) => e is InvalidDataException or JsonException or FormatException
        or OverflowException or InvalidCastException or FileNotFoundException or DirectoryNotFoundException;

    static IEnumerable<(string path,int slot,SlotMeta meta)> Sources(string dir, Action<string,string> skip, Action<string> note) {
        var hashes = new HashSet<string>();
        var slots = Combine(dir,"slots");
        if (Directory.Exists(slots)) foreach (string path in Directory.GetDirectories(slots,"slot*").OrderBy(x => x)) {
            if (!int.TryParse(GetFileName(path).Substring(4), out int slot) || slot < 1) {
                skip(path, "槽号无效");
                continue;
            }
            string index = Combine(path,"current.json");
            string selected = null;
            SlotMeta meta = null;
            try {
                if (File.Exists(index)) {
                    var head = JObject.Parse(File.ReadAllText(index));
                    string generation = head["generation"]?.Type == JTokenType.String ? (string)head["generation"] : null;
                    if (string.IsNullOrWhiteSpace(generation) || generation.IndexOfAny(GetInvalidFileNameChars()) >= 0 ||
                        generation.EndsWith(".") || generation.EndsWith(" ")) throw new InvalidDataException("generation 缺失或非法");
                    meta = head["meta"]?.ToObject<SlotMeta>();
                    selected = Combine(path,generation);
                } else {
                    selected = Directory.GetDirectories(path).Where(d => !GetFileName(d).StartsWith(".") && File.Exists(Combine(d,"save.sv")))
                        .OrderByDescending(d => File.GetLastWriteTimeUtc(Combine(d,"save.sv"))).FirstOrDefault();
                    if (selected == null) { skip(path,"没有可选的 save.sv"); continue; }
                }
                hashes.Add(Hash(Combine(selected,"save.sv")));
            } catch (Exception e) when (BadData(e)) {
                skip(selected == null ? index : Combine(selected,"save.sv"), e.Message);
                continue;
            }
            meta ??= new SlotMeta();
            meta.name ??= "旧槽位 " + slot;
            yield return (selected,slot,meta);
        }
        var flat = Combine(dir,"save.sv");
        if (File.Exists(flat)) {
            if (GetFileName(dir) == "mp_save" && hashes.Count > 0) note("已有多人槽位，忽略过时平铺档 " + flat);
            else if (hashes.Contains(Hash(flat))) note("忽略重复平铺档 " + flat);
            else yield return (dir,0,new SlotMeta { name = "旧平铺存档" });
        }
        string session = Combine(dir,"_session");
        if (File.Exists(Combine(session,"save.sv"))) {
            if (!File.Exists(flat) && hashes.Count == 0) yield return (session,0,new SlotMeta { name = "旧会话" });
            else note("忽略非当前会话 " + session);
        }
    }
    // The plan is durable before the first rename. A missing staged entry
    // plus matching content identifies our own move after an interrupted run.
    string Plan => Combine(pending,"plan.json");
    static string Fingerprint(string path) {
        if (File.Exists(path)) return Hash(path);
        Regular(path);
        return string.Join("|", Directory.GetFileSystemEntries(path).OrderBy(x => x,StringComparer.Ordinal)
            .Select(f => GetFileName(f) + ":" + Fingerprint(f)));
    }
    // File.Copy preserves Windows read-only attributes. Only clear them on
    // staged copies so both rollback and subsequent in-game saves can write.
    static void MakeWritable(string path) {
        Regular(path);
        if (Directory.Exists(path)) {
            foreach (var child in Directory.GetFileSystemEntries(path)) MakeWritable(child);
        } else {
            var file = new FileInfo(path);
            if (file.IsReadOnly) file.IsReadOnly = false;
        }
    }
    void Recover() {
        if (!Directory.Exists(pending)) return;
        Regular(pending);
        // Only our successful rename consumes result.json. A competing marker
        // leaves it staged, so we must still undo this plan's moves.
        if (File.Exists(done) && File.Exists(Plan) && !File.Exists(Combine(pending,"result.json"))) {
            File.Delete(Plan);
            if (!Directory.EnumerateFileSystemEntries(pending).Any()) Directory.Delete(pending);
            return;
        }
        if (File.Exists(Plan)) {
            var entries = JsonConvert.DeserializeObject<Dictionary<string,string>>(File.ReadAllText(Plan));
            foreach (var entry in entries.OrderByDescending(e => e.Key.EndsWith(".sv"))) {
                // Pre-separation plans used bare coop4-* names for both modes.
                bool mp = entry.Key.StartsWith("mp/", StringComparison.Ordinal);
                bool sp = entry.Key.StartsWith("sp/", StringComparison.Ordinal);
                string name = mp || sp ? entry.Key.Substring(3) : entry.Key;
                string prefix = sp ? "solo-" : "coop4-";
                if (name != GetFileName(name) || !name.StartsWith(prefix, StringComparison.Ordinal) ||
                    !(name.EndsWith(".sv") || (!sp && name.EndsWith(".coop"))) ||
                    !Guid.TryParseExact(GetFileNameWithoutExtension(name).Substring(prefix.Length),"N",out _))
                    throw new IOException("迁移日志无效");
                string dest = Combine(mp ? store.Root : root,name), src = Combine(pending,name);
                if (Directory.Exists(src) || File.Exists(src) || (!File.Exists(dest) && !Directory.Exists(dest))) continue;
                if (Fingerprint(dest) != entry.Value) throw new IOException("目标已被修改，请先移走 " + dest);
                if (Directory.Exists(dest)) Directory.Move(dest,src); else File.Move(dest,src);
            }
        }
        MakeWritable(pending);
        Directory.Delete(pending,true);
    }
    internal void Run(Action<int> afterMove = null) {
        using var gate = Lock();
        FirstFailure = Report = null;
        Step = "恢复上次事务";
        Recover();
        if (!Needed) return;
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N");
        string backup = Combine(store.State,"backup-" + stamp);
        string report = Combine(store.State,"migration-report-" + stamp + ".txt");
        var records = new List<SlotHead>();
        int skipped = 0;
        void Note(string text) => File.AppendAllText(report, text.Replace(backup, root).Replace('\r',' ').Replace('\n',' ') + Environment.NewLine);
        void Skip(string path, string reason) {
            skipped++;
            string failure = (reason.StartsWith(path, StringComparison.Ordinal) ? reason : path + "  " + reason).Replace(backup,root);
            FirstFailure ??= failure;
            Note("跳过，原档保留 " + failure);
        }
        try {
            Step = "1/4 复制并校验旧档";
            File.WriteAllText(report, $"备份 {backup}\n完成标记 {done}（写入后才算提交）\n");
            Report = report;
            foreach (var name in new[] {"sp_save","mp_save"}) {
                var source = Combine(root,name);
                if (Directory.Exists(source)) Copy(source,Combine(backup,name), excludeDirectory: name == "mp_save" ? GetFileName(store.Root) : null);
            }
            Directory.CreateDirectory(pending);
            var ids = new HashSet<int>(store.Ids);
            foreach (var mode in new[] {"sp_save","mp_save"}) {
                string folder = Combine(backup,mode);
                if (!Directory.Exists(folder)) continue;
                foreach (var old in Sources(folder, Skip, Note)) {
                    Step = "2/4 检查 " + mode + " / " + old.meta.name;
                    string source = Combine(root,old.path.Substring(backup.Length+1));
                    string body = Combine(old.path,"save.sv");
                    bool mp = mode == "mp_save";
                    int slot = old.slot;
                    if (mp && (slot == 0 || ids.Contains(slot))) {
                        slot = 1;
                        while (ids.Contains(slot)) slot++;
                    }
                    string id = (mp ? "coop4-" : "solo-") + Guid.NewGuid().ToString("N");
                    var head = new SlotHead { source = source, slot = slot, player = mp ? "host" : "solo",
                        destination = id + ".sv", meta = old.meta };
                    if (head.meta.savedAtUnix <= 0)
                        head.meta.savedAtUnix = new DateTimeOffset(File.GetLastWriteTimeUtc(body)).ToUnixTimeSeconds();
                    string side = Combine(pending,id + ".coop");
                    try {
                        if (mp) ValidatePayload(old.path,head,validate);
                        else Check(body);
                    } catch (Exception e) when (BadData(e)) {
                        Skip(body,e.Message);
                        continue;
                    }
                    if (mp) {
                        Copy(old.path,side,true);
                        WriteManifest(side,head);
                    }
                    string anchor = Combine(pending,head.destination);
                    File.Copy(body,anchor);
                    if (Hash(body) != Hash(anchor)) throw new IOException("迁移副本校验失败 " + source);
                    if (mp) ids.Add(slot);
                    records.Add(head);
                    Note($"已校验 {body} → {Combine(mp ? store.Root : root,head.destination)}");
                }
            }
            Note($"校验通过 {records.Count} 份，跳过坏档 {skipped} 份");
            if (records.Count == 0) throw new InvalidDataException("没有可迁移的旧档，未写完成标记。");
            Step = "3/4 校验提交清单";
            MakeWritable(pending);
            var files = Directory.GetFileSystemEntries(pending).OrderBy(p => p.EndsWith(".sv")).ToArray();
            bool Multiplayer(string path) => GetFileName(path).StartsWith("coop4-", StringComparison.Ordinal);
            string Target(string path) => Combine(Multiplayer(path) ? store.Root : root, GetFileName(path));
            foreach (var file in files)
                foreach (var ext in new[]{".sv",".coop"}) {
                    var target = ChangeExtension(Target(file),ext);
                    if (File.Exists(target) || Directory.Exists(target)) throw new IOException("目标已存在 " + target);
                }
            Json(Combine(pending,"result.json"),new {backup, records, report, skipped});
            Json(Plan + ".tmp",files.ToDictionary(file => (Multiplayer(file) ? "mp/" : "sp/") + GetFileName(file), Fingerprint));
            File.Move(Plan + ".tmp", Plan);
            int n = 0;
            foreach (string file in files) {
                Step = $"4/4 发布 {++n}/{files.Length}";
                var dest = Target(file);
                if (Directory.Exists(file)) Directory.Move(file,dest); else File.Move(file,dest);
                afterMove?.Invoke(n);
            }
            File.Move(Combine(pending,"result.json"),done);
        } catch (Exception e) {
            Recover();
            if (Report != null) {
                try { Note("未提交，原档保留 " + e.Message); }
                catch (Exception err) when (err is IOException or UnauthorizedAccessException) { Report = null; }
            }
            throw;
        }
        Step = $"已迁移 {records.Count} 份，跳过坏档 {skipped} 份。原档保留。重新进入主菜单后刷新官方列表。";
        try {
            Recover();
            Note("已提交，完成标记已写入。");
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
            Step += "提交后清理或报告追加失败 " + e.Message;
        }
    }
}
#endif
