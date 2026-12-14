using System;
using System.IO;
using System.Linq;
using System.Reflection;
using CuSave.Contracts;
using HarmonyLib;

namespace CuSave.Runtime;

internal static class CoreSaveBridge {
    internal const string Owner = "net.cucorelib";
    static Func<ISinglePlayerSlots> solo;
    static Func<bool> multiplayer;
    static Func<bool> networkWriter;
    static bool installed;
    internal static void Install(Harmony patches, Func<ISinglePlayerSlots> single, Func<bool> inRoom, Func<bool> writing) {
        if (installed) return;
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "CUCoreLib");
        if (assembly == null) return;
        var coordinator = assembly.GetType("CUCoreLib.Saving.SaveCoordinator", false);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var path = coordinator?.GetMethod("TryGetSavePath", flags);
        var embed = coordinator?.GetMethod("EmbedIntoSaveFile", flags);
        if (path?.ReturnType != typeof(bool) || path.GetParameters().Length != 2 ||
            path.GetParameters()[1].ParameterType != typeof(string).MakeByRefType() ||
            embed?.ReturnType != typeof(void) || embed.GetParameters().Length != 0)
            throw new NotSupportedException("Unsupported CUCoreLib save-provider ABI. Expected 1.2.");
        solo = single; multiplayer = inRoom; networkWriter = writing;
        patches.Patch(path, postfix: new HarmonyMethod(typeof(CoreSaveBridge), nameof(SelectPath)));
        patches.Patch(embed, prefix: new HarmonyMethod(typeof(CoreSaveBridge), nameof(AllowEmbed)));
        installed = true;
    }
    static bool AllowEmbed() => multiplayer() ? networkWriter() : solo()?.Writing == true;
    static void SelectPath(ref bool __result, ref string __1) {
        if (!__result || multiplayer()) return;
        var slot = solo();
        string dir = slot?.Writing == true ? slot.WritePath : slot?.LoadPrepared == true ? slot.ReadPath : null;
        __1 = dir == null ? null : Path.Combine(dir, "save.sv");
        __result = dir != null;
    }
}
