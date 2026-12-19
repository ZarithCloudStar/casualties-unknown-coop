#if FULLGAME
using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using CasualtiesTogetherUtils;
using Mode = Together.SlotPicker.Mode;

namespace Together;

internal static class SaveSlotMenu {
    static Action<int,string> accept;
    static bool checkedLegacy, legacyCheckRequested;
    static readonly FieldInfo StartedLoadingField = typeof(PreRunScript).GetField("startedLoading",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    static string message;
    static SlotPicker picker;
    static OfficialSaveList listView;
    static bool clearFocus;
    static Vector2 detailsScroll;
    static LegacyMigration migration;
    static Task work;
    internal static bool IsOpen => migration != null || accept != null || message != null;
    internal static bool IsTransferOpen => picker?.Transfer == true;
    internal static void Open(bool load, Action<int,string> callback) => OpenPage(load ? Mode.Load : Mode.Save, callback);
    internal static void OpenTransferSource(Action<int,string> callback) => OpenPage(Mode.Send, callback);
    internal static void OpenTransferReceive(Action<int,string> callback) => OpenPage(Mode.Receive, callback);
    static void OpenPage(Mode page, Action<int,string> callback) {
        if (IsOpen || callback == null) return;
        picker = new SlotPicker(page, SaveSlots.Store.MenuHeads());
        accept = callback;
        detailsScroll = Vector2.zero;
    }
    static void ClosePicker() {
        accept = null;
        picker = null;
        listView?.Dispose();
        listView = null;
        clearFocus = false;
    }
    internal static void ShowError(string text) {
        if (!Net.IsDedicatedServer) message = text;
    }
    static bool MigrationMenuReady() {
        PreRunScript pre = PreRunScript.instance;
        if (!Util.IsInMainMenu() || pre == null || !UIMainMenu.IsOpen()) return false;
        if (pre.contentWarning != null && pre.contentWarning.activeSelf) return false;
        if (pre.tutorialWarning != null && pre.tutorialWarning.activeSelf) return false;
        if (pre.creditsScreen != null && pre.creditsScreen.activeSelf) return false;
        if (ScrollableText.textExists) return false;
        if (StartedLoadingField != null && StartedLoadingField.GetValue(pre) is true) return false;
        return true;
    }
    internal static void OnMultiplayerMenuOpened() {
        if (!checkedLegacy) legacyCheckRequested = true;
    }
    static void CheckLegacy() {
        legacyCheckRequested = false;
        checkedLegacy = true;
        try {
            var candidate = new LegacyMigration(SaveSlots.Store, folder => SaveSlots.ValidateCore(folder, _ => {}));
            if (candidate.Needed) migration = candidate;
        } catch (Exception e) { ShowError("旧档检测失败 " + e.Message); }
    }
    static void DeferMigration() => migration = null;
    internal static void Tick() {
        if (legacyCheckRequested && !DedicatedServer.Active && !Net.IsRunning &&
            MigrationMenuReady() && !IsOpen && !UpdateChecker.PopupOpen) CheckLegacy();
        if (work != null && work.IsCompleted) {
            var error = work.Exception;
            work = null;
            message = migration.Step;
            if (error != null) message += "\n" + error.GetBaseException().Message + "\n原档保留。关闭后可重试。";
            if (error != null || migration.FirstFailure != null)
                log.warn($"SLOTS: {message}\n首个坏档 {migration.FirstFailure}\n报告 {migration.Report}");
            if (migration.FirstFailure != null) {
                string failure = migration.FirstFailure.Replace(SaveSlots.Store.LegacyRoot, "");
                message += "\n首个坏档 " + (failure.Length > 180 ? "…" + failure.Substring(failure.Length - 180) : failure);
            }
            if (migration.Report != null) message += "\n报告 .coop4/" + System.IO.Path.GetFileName(migration.Report);
            if (error == null) migration = null;
        }
        if (accept != null && !Net.IsRunning && !IsTransferOpen) ClosePicker();
    }
    static void MigrationPanel() {
        GUILayout.Label("旧存档迁移到 1.1");
        if (work != null) { GUILayout.Label(migration.Step ?? "准备备份…"); return; }
        GUILayout.Label("发现旧存档。先校验备份，再新增官方单人档和多人存档。旧目录保持不变。");
        if (GUILayout.Button("备份并迁移")) {
            work = Task.Run(() => migration.Run());
            return;
        }
        if (GUILayout.Button("稍后（下次启动）")) DeferMigration();
    }
    static string SavedTime(SlotMeta meta) {
        if (meta.savedAtUnix <= 0) return "时间未知";
        try { return DateTimeOffset.FromUnixTimeSeconds(meta.savedAtUnix).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"); }
        catch (ArgumentOutOfRangeException) { return "时间未知"; }
    }
    static string Players(SlotHead head) {
        int count = head.meta.playerCount > 0 ? head.meta.playerCount : head.players?.Length ?? 0;
        return count > 0 ? $"{count} 人" : "人数未知";
    }
    static string Title(SlotHead head) => SaveSlotStore.CleanName(head.meta.name).Replace('\n',' ').Replace('\r',' ');
    static void SelectRow(SlotHead head) {
        picker.Select(head);
        detailsScroll = Vector2.zero;
        clearFocus = true; // GUI.FocusControl must run inside OnGUI.
    }
    internal static bool AllowEvents(EventSystem events) {
        if (!IsOpen) return true;
        bool visible = message == null && !UpdateChecker.PopupOpen && !JoinModNotice.IsOpen &&
            !ReturnToSingleplayerUI.IsOpen && !LoadReconnectLoading.BlocksInput;
        return listView?.AllowEvents(events, visible) == true;
    }

    // IMGUI normally paints the entire panel over screen-space canvases.
    // Leave the native viewport uncovered, including the scrollbar.
    static void Backdrop(Rect panel, Rect list) {
        var fill = new Color(.025f, .03f, .045f, .96f);
        MenuDialogUI.Fill(Rect.MinMaxRect(panel.x, panel.y, panel.xMax, list.y), fill);
        MenuDialogUI.Fill(Rect.MinMaxRect(panel.x, list.yMax, panel.xMax, panel.yMax), fill);
        MenuDialogUI.Fill(Rect.MinMaxRect(panel.x, list.y, list.x, list.yMax), fill);
        MenuDialogUI.Fill(Rect.MinMaxRect(list.xMax, list.y, panel.xMax, list.yMax), fill);
        MenuDialogUI.Box(panel, Color.clear, new Color(.65f, .67f, .7f));
        UIBullshit.CheckCursorOverlap(new Rect(0, 0, Screen.width, Screen.height));
    }
    static void Details(Rect area, float scale, float gap) {
        MenuDialogUI.Box(area, new Color(.04f,.045f,.06f), new Color(.27f,.29f,.32f));
        var head = picker.Selected;
        var title = MenuDialogUI.Text(scale, 1.1f);
        var body = MenuDialogUI.Text(scale);
        var muted = MenuDialogUI.Text(scale, .85f, MenuDialogUI.Muted);
        var accent = MenuDialogUI.Text(scale, .9f, MenuDialogUI.Accent);
        var view = new Rect(area.x + gap, area.y + gap, area.width - gap * 2, area.height - gap * 2);
        float width = view.width - 18;
        string caption = head != null ? $"槽位 {head.slot:00}" : picker.Writing ? "空槽位" : "存档详情";
        string heading = head != null ? Title(head) : picker.Writing ? "新建多人存档" : "尚无可用存档";
        string info;
        if (head == null) {
            info = picker.Writing ? "保存到新槽位，保留所有已有存档。" : "主机保存进度后，存档会出现在左侧列表中。";
        } else {
            var m = head.meta;
            info = $"保存时间   {SavedTime(m)}\n层数   第 {m.layer+1} 层\n玩家   {Players(head)}\n主机   {m.hostName ?? "未记录"}\n模组版本   {m.modVersion ?? "未记录"}";
            if (!string.IsNullOrWhiteSpace(m.buildTag)) info += "\n构建   " + m.buildTag;
        }
        bool edit = picker.Page == Mode.Save;
        string note = picker.Confirming ? "再次确认将覆盖此存档。" : head != null && picker.Writing ? "此槽位已有存档，覆盖前需再次确认。" : "";
        float fieldHeight = Mathf.Max(36, body.fontSize * 1.9f);
        float total = MenuDialogUI.TextHeight(caption, accent, width) + MenuDialogUI.TextHeight(heading, title, width)
            + MenuDialogUI.TextHeight(info, body, width) + MenuDialogUI.TextHeight(note, accent, width) + 6 * gap
            + (edit ? MenuDialogUI.TextHeight("存档名称", muted, width) + fieldHeight : 0);
        var content = new Rect(0, 0, width, total);
        detailsScroll = GUI.BeginScrollView(view, detailsScroll, content);
        try {
            float y = MenuDialogUI.Label(content, 0, caption, accent);
            y = MenuDialogUI.Label(content, y + gap / 2, heading, title);
            MenuDialogUI.Fill(new Rect(0, y + gap, width, 1), new Color(.3f,.32f,.36f));
            y = MenuDialogUI.Label(content, y + gap * 2, info, body);
            if (edit) {
                y = MenuDialogUI.Label(content, y + gap, "存档名称", muted);
                var field = MenuDialogUI.Text(scale, 1, Color.white, false);
                field.clipping = TextClipping.Clip;
                field.alignment = TextAnchor.MiddleLeft;
                field.padding = new RectOffset(8,8,0,0);
                var box = new Rect(0,y + gap / 2,width,fieldHeight);
                MenuDialogUI.Box(box, Color.black, MenuDialogUI.Muted);
                picker.Edit(GUI.TextField(box, picker.Name, 48, field));
                y = box.yMax;
            }
            if (note.Length > 0) MenuDialogUI.Label(content, y + gap, note, accent);
        } finally { GUI.EndScrollView(); }
    }
    static void Picker() {
        if (listView?.Alive != true) listView = new OfficialSaveList(picker, SelectRow);
        if (clearFocus) {
            GUI.FocusControl(null);
            clearFocus = false;
        }
        Rect panel = MenuDialogUI.PanelBounds(1080, 740, out float scale);
        float pad = Mathf.Max(10,22 * scale), gap = Mathf.Max(7,14 * scale);
        var area = new Rect(panel.x + pad, panel.y + pad, panel.width - 2 * pad, panel.height - 2 * pad);
        var body = MenuDialogUI.Text(scale, 1, Color.white, false);
        var muted = MenuDialogUI.Text(scale, .82f, MenuDialogUI.Muted, false);
        body.clipping = muted.clipping = TextClipping.Clip;
        var (title, hint, action) = picker.Page switch {
            Mode.Load => ("继续探险", "选择多人存档，查看详情后继续。", "确认读取"),
            Mode.Send => ("主机移交", "选择要交给新主机的多人存档。", "确认选择"),
            Mode.Receive => ("接收多人存档", "选择保存位置，确认后接收主机移交。", "接收并保存"),
            _ => ("保存并退出", "新建存档，或选择已有进度进行覆盖。", "新建并保存")
        };
        var heading = MenuDialogUI.Text(scale, 1.3f);
        float hintY = area.y + MenuDialogUI.TextHeight(title, heading, area.width) + gap * .35f;
        float y = hintY + MenuDialogUI.TextHeight(hint, muted, area.width) + gap;
        float height = Mathf.Max(34, body.fontSize * 2);
        var footer = new Rect(area.x, area.yMax - height, area.width, height);
        var list = new Rect(area.x, y, area.width * .55f - gap, footer.y - gap - y);
        listView.Place(list);
        Backdrop(panel, list);
        MenuDialogUI.Label(area, area.y, title, heading);
        MenuDialogUI.Label(area, hintY, hint, muted);
        if (picker.RowCount == 0) MenuDialogUI.Label(list, list.y, "暂无多人存档", muted);
        Details(new Rect(list.xMax + gap, y, area.xMax - list.xMax - gap, list.height), scale, gap);
        if (picker.Writing && picker.Selected != null) action = picker.Confirming ? "确认覆盖并保存" : "覆盖此存档…";
        float cancel = footer.width * .23f;
        if (MenuDialogUI.Button(new Rect(footer.x, footer.y, cancel, height), "取消", scale)) { ClosePicker(); return; }
        if (MenuDialogUI.Button(new Rect(footer.x + cancel + gap, footer.y, footer.width - cancel - gap, height),
            action, scale, picker.CanSubmit, true)) Submit();
    }
    static void Submit() {
        if (!picker.Submit(SaveSlots.Store, out int slot, out string name)) return;
        var callback = accept;
        ClosePicker();
        callback(slot, name);
    }
    internal static void Draw() {
        if (accept != null && message == null) {
            bool enabled = GUI.enabled;
            try { GUI.enabled = true; Picker(); }
            catch (Exception e) { ClosePicker(); message = e.Message; }
            finally { GUI.enabled = enabled; }
            return;
        }
        UIBullshit.CheckCursorOverlap(new Rect(0,0,Screen.width,Screen.height));
        float w = Mathf.Min(Screen.width,560), h = Mathf.Min(Screen.height,460);
        GUILayout.BeginArea(new Rect((Screen.width-w)/2,(Screen.height-h)/2,w,h), GUI.skin.box);
        try {
            if (message != null) {
                GUILayout.Label(message);
                if (GUILayout.Button("关闭")) message = null;
            } else if (migration != null) MigrationPanel();
        } catch (Exception e) { message = e.Message; }
        finally { GUILayout.EndArea(); }
    }
}

[HarmonyPatch(typeof(Plugin), "Update")]
internal static class SaveSlotMenuTick {
    static void Postfix() {
        SaveSlots.Tick();
        SaveSlotMenu.Tick();
    }
}
[HarmonyPatch(typeof(EventSystem), "Update")]
internal static class SaveSlotMenuEvents {
    static bool Prefix(EventSystem __instance) => SaveSlotMenu.AllowEvents(__instance);
}
// Native menu icons also poll raw mouse input outside the EventSystem.
[HarmonyPatch(typeof(AdaptiveButton), "Update")]
internal static class SaveSlotMenuButtons {
    static bool Prefix() => !SaveSlotMenu.IsOpen;
}
[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.HandleInput))]
internal static class SaveSlotMenuInput {
    [HarmonyPriority(Priority.First)]
    static bool Prefix(PlayerCamera __instance) {
        if (!SaveSlotMenu.IsOpen) return !UpdateChecker.PopupOpen;
        if (__instance.body != null) __instance.body.moveDir = Vector2.zero;
        return false;
    }
}
#endif
