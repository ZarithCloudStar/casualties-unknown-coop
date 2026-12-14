using Newtonsoft.Json;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;

using CuSave.Contracts;

namespace CuSave.Runtime;

// No Unity/network dependencies. Published generations are immutable; current.json
// is the single atomic commit point (data and metadata switch together).
internal sealed class SaveSlotStore : ISlotStore {
    internal const int Count = 5;
    readonly string root;
    readonly bool requireRules;
    static readonly ConcurrentDictionary<string, object> gates = new(StringComparer.OrdinalIgnoreCase);
    readonly object gate;
    readonly Func<SaveContext> context;
    bool publishing;
    public void Publish(SaveRequest request, Action<ISaveTransaction> writeAndValidate) {
        if (request.Id.Value == Guid.Empty || request.Metadata == null || writeAndValidate == null)
            throw new ArgumentException("Invalid save operation.");
        if (requireRules != (request.Kind != SaveKind.Single))
            throw new InvalidOperationException("Wrong save root.");
        lock (gate) {
            if (publishing) throw new InvalidOperationException("Nested slot publication.");
            publishing = true;
            try {
                CheckOwner(request);
                Publish(request.Slot, request.Metadata, requireRules ? Working : null, stage => {
                    var transaction = new SaveTransaction(request.Id, stage);
                    try {
                        writeAndValidate(transaction);
                        CheckOwner(request);
                        transaction.RequireCommit();
                    } finally { transaction.Close(); }
                });
            } finally { publishing = false; }
        }
    }
    void CheckOwner(SaveRequest request) {
        if (context == null) return;
        SaveContext now = context();
        if (!SavePolicy.CanWrite(request, now) ||
            !string.Equals(root, Path.GetFullPath(now.Root), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Save role, session or world changed.");
    }
    public void ResetWorking() {
        lock (gate) {
            using var writer = LockWriter();
            if (!Directory.Exists(Working)) return;
            var previous = Path.Combine(root, "_session.previous");
            if (Directory.Exists(previous)) Directory.Delete(previous, true);
            Directory.Move(Working, previous);
        }
    }
    internal bool CopySoloLegacy(string path, SlotMeta meta, Action<string> validate) {
        if (requireRules) throw new InvalidOperationException("Not a solo store.");
        lock (gate) {
            using var writer = LockWriter();
            if (HasAny || !File.Exists(path)) return false;
            PublishCore(1, meta, null, stage => {
                File.Copy(path, Path.Combine(stage, "save.sv"));
                validate(stage);
            });
            WriteActive(1);
            return true;
        }
    }
    // MP slots carry mp_rules.json; SP slots are the vanilla save.sv only.
    internal SaveSlotStore(string root, bool requireRules = true, Func<SaveContext> context = null) {
        this.context = context;
        this.root = Path.GetFullPath(root);
        this.requireRules = requireRules;
        gate = gates.GetOrAdd(this.root, _ => new object());
    }
    public string Working => Path.Combine(root, "_session");
    string Slot(int slot) {
        if (slot < 1 || slot > Count) throw new ArgumentOutOfRangeException(nameof(slot));
        return Path.Combine(root, "slots", "slot" + slot);
    }
    internal static string CleanName(string input) {
        var text = new StringBuilder();
        foreach (char c in (input ?? "").Normalize()) {
            if (char.IsControl(c) || char.IsSurrogate(c) || "<>:\"/\\|?*".IndexOf(c) >= 0 || Path.GetInvalidFileNameChars().Contains(c)) continue;
            text.Append(c);
        }
        string name = text.ToString().Replace("..", "").Trim().Trim('.').Trim();
        if (name.Length > 24) name = name.Substring(0, 24).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("存档名称不能为空，请输入名称（最多 24 字）。");
        return name;
    }
    public SlotHead Read(int slot) {
        lock (gate) return ReadCore(slot);
    }
    SlotHead ReadCore(int slot) {
        string file = Path.Combine(Slot(slot), "current.json");
        if (!File.Exists(file)) return null;
        SlotHead head;
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream)) head = JsonConvert.DeserializeObject<SlotHead>(reader.ReadToEnd());
        if (head?.meta == null || head.meta.schema != 1 || !Guid.TryParseExact(head.generation, "N", out _))
            throw new InvalidDataException("槽位索引损坏或格式不受支持。");
        if (!File.Exists(Path.Combine(Slot(slot), head.generation, "save.sv"))) throw new InvalidDataException("槽位缺少主机存档。");
        return head;
    }
    public string Data(int slot) {
        var head = Read(slot) ?? throw new InvalidDataException("空槽位不能加载。");
        return Path.Combine(Slot(slot), head.generation);
    }
    internal bool HasAny => Enumerable.Range(1, Count).Any(i => File.Exists(Path.Combine(Slot(i), "current.json")));
    public int ReadActive() {
        string file = Path.Combine(root, "active_slot.json");
        if (!File.Exists(file)) return 0;
        int slot = JsonConvert.DeserializeObject<int>(File.ReadAllText(file));
        return slot >= 1 && slot <= Count ? slot : 0;
    }
    public void WriteActive(int slot) {
        if (slot != 0) Slot(slot);
        AtomicJson(Path.Combine(root, "active_slot.json"), slot);
    }
    internal void Publish(int slot, SlotMeta meta, string source, Action<string> writeAndValidate) {
        lock (gate) {
            using var writerLock = LockWriter();
            PublishCore(slot, meta, source, writeAndValidate);
        }
    }
    FileStream LockWriter() {
        Directory.CreateDirectory(root);
        return new FileStream(Path.Combine(root, ".slot-writer.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    public Action PublishTransfer(int slot, SlotMeta meta, string source, Action<string> validate) {
        lock (gate) {
            using var writerLock = LockWriter();
            var previous = ReadCore(slot);
            SaveContext before = context?.Invoke() ?? default;
            if (!requireRules || (context != null && (before.Role != SaveRole.Host || before.Preserve ||
                !string.Equals(Path.GetFullPath(before.Root), root, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("Only the new host can import a transfer.");
            string generation = PublishCore(slot, meta, source, folder => {
                validate(folder);
                if (context == null) return;
                SaveContext after = context();
                if (after.Role != before.Role || after.SessionId != before.SessionId || after.WorldId != before.WorldId ||
                    after.Preserve || !string.Equals(before.Root, after.Root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Handoff session changed.");
            });
            return () => {
                lock (gate) {
                    using var rollbackLock = LockWriter();
                    if (ReadCore(slot)?.generation != generation)
                        throw new IOException("The receiving slot changed during handoff.");
                    string index = Path.Combine(Slot(slot), "current.json");
                    if (previous == null) File.Delete(index);
                    else AtomicJson(index, previous);
                }
            };
        }
    }

    string PublishCore(int slot, SlotMeta meta, string source, Action<string> writeAndValidate) {
        meta.name = CleanName(meta.name);
        string parent = Slot(slot);
        Directory.CreateDirectory(parent);
        string previous = null;
        try { previous = Read(slot)?.generation; } catch { /* Explicit overwrite can repair a corrupt head. */ }
        string generation = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(parent, ".tmp-" + generation);
        string destination = Path.Combine(parent, generation);
        bool published = false;
        try {
            Directory.CreateDirectory(staging);
            if (Directory.Exists(source)) CopyTree(source, staging);
            writeAndValidate(staging);
            if (!File.Exists(Path.Combine(staging, "save.sv"))
                || (requireRules && !File.Exists(Path.Combine(staging, "mp_rules.json"))))
                throw new InvalidDataException("存档文件不完整，未替换旧存档。");
            // Flush every staged file before publishing its immutable generation.
            foreach (string file in Directory.GetFiles(staging, "*", SearchOption.AllDirectories))
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) stream.Flush(true);
            Directory.Move(staging, destination);
            AtomicJson(Path.Combine(parent, "current.json"), new SlotHead { generation = generation, meta = meta });
            published = true;
            // Keep the preceding generation for manual recovery. Cleanup is deliberately
            // separate from the commit; a cleanup failure must never undo a good save.
            try {
                foreach (string dir in Directory.GetDirectories(parent)) {
                    string name = Path.GetFileName(dir);
                    if (previous != null && name != generation && name != previous && Guid.TryParseExact(name, "N", out _))
                        try { Directory.Delete(dir, true); } catch { }
                }
            } catch { }
        } finally {
            if (Directory.Exists(staging)) { try { Directory.Delete(staging, true); } catch { } }
            if (!published && Directory.Exists(destination)) { try { Directory.Delete(destination, true); } catch { } }
        }
        return generation;
    }
    public void PrepareLoad(int slot, Action<string> validate) {
        lock (gate) {
            using var writer = LockWriter();
            PrepareLoadCore(slot, validate);
        }
    }
    void PrepareLoadCore(int slot, Action<string> validate) {
        string source = Data(slot);
        validate(source); // Never disturb the live working directory on preflight failure.
        string temp = Path.Combine(root, "_load-" + Guid.NewGuid().ToString("N"));
        string backup = Path.Combine(root, "_session.previous");
        try {
            CopyTree(source, temp);
            validate(temp);
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            if (Directory.Exists(Working)) Directory.Move(Working, backup);
            try { Directory.Move(temp, Working); }
            catch { if (Directory.Exists(backup)) Directory.Move(backup, Working); throw; }
        } finally {
            if (Directory.Exists(temp)) { try { Directory.Delete(temp, true); } catch { } }
        }
    }
    public bool Migrate(Func<string, SlotMeta> readMeta, Action<string> validate) {
        lock (gate) {
            if (HasAny || !File.Exists(Path.Combine(root, "save.sv"))) return false;
            using var writer = LockWriter();
            return MigrateLocked(readMeta, validate);
        }
    }
    bool MigrateLocked(Func<string, SlotMeta> readMeta, Action<string> validate) {
        // Only legacy root files/player directories are copied. Reserved directories
        // are excluded, including abandoned stages from an interrupted migration.
        if (HasAny || !File.Exists(Path.Combine(root, "save.sv"))) return false;
        var meta = readMeta(root);
        meta.name = "旧存档（自动迁移）";
        PublishCore(1, meta, null, stage => {
            foreach (string file in Directory.GetFiles(root)) {
                string name = Path.GetFileName(file);
                if (name == "active_slot.json" || name == "slot_meta.json" || name == ".slot-writer.lock" || name.Contains(".tmp-")) continue;
                File.Copy(file, Path.Combine(stage, name));
            }
            foreach (string dir in Directory.GetDirectories(root)) {
                string name = Path.GetFileName(dir);
                if (name == "slots" || name.StartsWith("_", StringComparison.Ordinal) || name.StartsWith(".", StringComparison.Ordinal)) continue;
                CopyTree(dir, Path.Combine(stage, name));
            }
            validate(stage);
        });
        WriteActive(1);
        return true;
    }
    internal static void CopyTree(string source, string target) {
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException("不允许存档目录链接。");
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source)) {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("不允许存档文件链接。");
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        }
        foreach (string dir in Directory.GetDirectories(source)) CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
    static void AtomicJson(string file, object value) {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp = file + ".tmp-" + Guid.NewGuid().ToString("N");
        try {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, Formatting.Indented));
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
            }
            // Atomic content replacement must also work for a user with Modify
            // access who cannot merge optional ACL/metadata from the old file.
            if (File.Exists(file)) {
                string backup = Path.GetFileName(file) == "current.json" ? Path.Combine(Path.GetDirectoryName(file), "current.previous.json") : null;
                File.Replace(temp, file, backup, true);
            }
            else File.Move(temp, file);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
