using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Together;

internal static class AtomicCheckpoint {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string existing, string replacement, int flags);

    internal static void Replace(string temp, string target, string backup = null) {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            File.Replace(temp, target, backup);
            return;
        }
        // ReplaceFile needs ACL rights even in a writable directory. Use a
        // same-volume rename, with no copy/delete fallback on failure.
        if (backup != null) File.Copy(target, backup);
        const int ReplaceExisting = 1, WriteThrough = 8;
        if (!MoveFileEx(temp, target, ReplaceExisting | WriteThrough))
            throw new IOException("Checkpoint rename failed: " + Marshal.GetLastWin32Error());
    }

    // Keep incomplete first saves out of STEAM_*/NAME_* enumeration. Staging
    // beside the destination also keeps both renames on the same filesystem.
    internal static void Write(string folder, byte[] bytes, Action<string> validate) {
        var parent = Path.GetDirectoryName(Path.GetFullPath(folder));
        var stage = Path.Combine(parent, ".checkpoint-" + Guid.NewGuid().ToString("N"));
        var temp = Path.Combine(stage, "save.sv");
        var target = Path.Combine(folder, "save.sv");
        Directory.CreateDirectory(stage);
        try {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                output.Write(bytes, 0, bytes.Length);
                output.Flush(true);
            }
            validate(temp);
            if (!Directory.Exists(folder)) Directory.Move(stage, folder);
            else {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Refusing a linked checkpoint directory.");
                if (File.Exists(target)) Replace(temp, target);
                else File.Move(temp, target);
            }
        } finally {
            // Never turn successful publication into a failure on cleanup.
            try {
                if (Directory.Exists(stage)) {
                    File.Delete(temp);
                    Directory.Delete(stage);
                }
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
