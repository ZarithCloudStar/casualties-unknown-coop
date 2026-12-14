using System;
using CuSave.Contracts;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CuSave.Runtime;

internal sealed class SlotScreen : ISlotPicker {
    sealed class Row { internal SlotHead head; internal string error; }
    readonly SlotService service;
    Row[] rows;
    bool solo, load, confirmed, transferSource, transferReceive;
    int selected;
    string name = "", error = "";
    Action<int,string> accept;
    SaveContext opened;
    WorldGeneration world;
    PreRunScript menu;
    GameObject blocker, previousSelection;
    Vector2 scroll, detailsScroll;

    internal SlotScreen(SlotService service) { this.service = service; }
    public bool IsOpen => accept != null || !string.IsNullOrEmpty(error);
    public bool IsTransferOpen => IsOpen && (transferSource || transferReceive);
    bool Current(SaveContext initial, WorldGeneration previousWorld, PreRunScript previousMenu) {
        var current = service.Context();
        return initial.Role == current.Role && initial.SessionId == current.SessionId &&
            initial.WorldId == current.WorldId && ReferenceEquals(previousWorld, WorldGeneration.world) &&
            (previousWorld != null || ReferenceEquals(previousMenu, PreRunScript.instance));
    }
    void Bind() {
        opened = service.Context();
        world = WorldGeneration.world;
        menu = PreRunScript.instance;
        try { BlockCanvas(); } catch { Close(); throw; }
    }
    public void Open(SlotPage page, Action<int,string> onAccept) {
        if (IsOpen || onAccept == null) return;
        solo = page == SlotPage.SoloLoad || page == SlotPage.SoloSave;
        bool receiver = page == SlotPage.Receive;
        var role = service.Context().Role;
        if (role != (solo ? SaveRole.Solo : receiver ? SaveRole.Client : SaveRole.Host)) return;
        var store = service.Store(solo);
        rows = new Row[SaveSlotStore.Count];
        for (int i = 0; i < rows.Length; i++) {
            rows[i] = new Row();
            try { rows[i].head = store.Read(i + 1); }
            catch (Exception e) { rows[i].error = "存档损坏或不可读取"; service.Log(e.Message); }
        }
        load = page == SlotPage.SoloLoad || page == SlotPage.HostLoad;
        transferSource = page == SlotPage.Send; transferReceive = receiver;
        selected = 0; confirmed = false; scroll = detailsScroll = Vector2.zero;
        name = ""; error = ""; accept = onAccept;
        Bind();
    }
    public void ShowError(bool single, string message) {
        if (service.Context().Role == SaveRole.Dedicated || string.IsNullOrEmpty(message)) return;
        if (IsOpen) Close();
        solo = single;
        error = message;
        Bind();
    }
    void BlockCanvas() {
        if (blocker != null) return;
        previousSelection = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        blocker = new GameObject("SaveSlotInputBlocker", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        var canvas = blocker.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = short.MaxValue;
        var panel = new GameObject("遮挡底层按钮", typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(blocker.transform, false);
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = Color.black;
    }
    void Close() {
        accept = null; error = ""; rows = null; selected = 0;
        transferSource = transferReceive = false;
        if (blocker != null) UnityEngine.Object.Destroy(blocker);
        blocker = null;
        if (EventSystem.current != null && previousSelection != null && previousSelection.activeInHierarchy)
            EventSystem.current.SetSelectedGameObject(previousSelection);
        previousSelection = null;
    }

    internal void Tick() {
        if (IsOpen && !Current(opened, world, menu)) Close();
    }
    public void Draw() {
        if (!IsOpen || !Current(opened, world, menu)) return;
        bool enabled = GUI.enabled;
        try {
            GUI.enabled = true;
            Rect panel = MenuDialogUI.Panel(1080, 740, out float scale);
            float pad = Mathf.Max(12, 22 * scale), gap = Mathf.Max(8, 14 * scale);
            Rect area = new Rect(panel.x + pad, panel.y + pad, panel.width - pad * 2, panel.height - pad * 2);
            var title = MenuDialogUI.Text(scale, 1.3f);
            var body = MenuDialogUI.Text(scale);
            var muted = MenuDialogUI.Text(scale, .85f, MenuDialogUI.Muted);
            if (accept == null) {
                float yError = MenuDialogUI.Label(area, area.y, "存档操作提示", title);
                MenuDialogUI.Label(area, yError + gap, error, body);
                if (MenuDialogUI.Button(new Rect(area.xMax - 140 * scale, area.yMax - 42 * scale, 140 * scale, 42 * scale), "关闭", scale)) Close();
                return;
            }
            string heading = solo
                ? "单人存档"
                : transferSource ? "发送多人存档" : transferReceive ? "保存接收的多人存档" : load ? "继续探险" : "保存并退出";
            string hint = solo
                ? "选择存档槽位，保存或读取单人进度。"
                : transferSource ? "选择要发送给新主机的存档槽位" : transferReceive ? "选择一个槽位保存对方发送的存档" : load ? "选择存档槽位，确认后继续旅程" : "选择存档槽位，为这段旅程命名";
            float y = MenuDialogUI.Label(area, area.y, heading, title);
            y = MenuDialogUI.Label(area, y + gap * .4f, hint, muted);
            float buttonHeight = Mathf.Max(34, body.fontSize * 1.9f);
            Rect footer = new Rect(area.x, area.yMax - buttonHeight, area.width, buttonHeight);
            Rect content = new Rect(area.x, y + gap, area.width, Mathf.Max(40, footer.y - gap - y - gap));
            bool columns = content.width >= 650;
            Rect list = columns ? new Rect(content.x, content.y, content.width * .55f - gap, content.height) :
                new Rect(content.x, content.y, content.width, content.height * .53f - gap);
            Rect detail = columns ? new Rect(list.xMax + gap, content.y, content.xMax - list.xMax - gap, content.height) :
                new Rect(content.x, list.yMax + gap, content.width, content.yMax - list.yMax - gap);
            DrawRows(list, scale, body, muted, gap);
            DrawDetails(detail, scale, body, muted, gap);
            float cancelWidth = Mathf.Min(180 * scale, footer.width * .3f);
            bool cancel = MenuDialogUI.Button(new Rect(footer.x, footer.y, cancelWidth, footer.height), "取消", scale);
            string action = transferSource ? "选择此存档" : transferReceive ? (confirmed ? "确认覆盖并保存" : "保存到此槽位") : load ? "确认加载" : confirmed ? "确认覆盖并保存" :
                selected > 0 && (rows[selected - 1].head != null || rows[selected - 1].error != null) ? "覆盖此槽位…" : "新建并保存";
            bool submit = MenuDialogUI.Button(new Rect(footer.x + cancelWidth + gap, footer.y, footer.width - cancelWidth - gap, footer.height), action, scale, selected != 0, selected != 0);
            if (cancel) { Close(); return; }
            if (submit) Submit();
        } finally { GUI.enabled = enabled; }
    }
    static string SavedTime(SlotMeta meta, bool full = false) {
        try { return DateTimeOffset.FromUnixTimeSeconds(meta.savedAtUnix).LocalDateTime.ToString(full ? "yyyy-MM-dd HH:mm:ss" : "MM-dd HH:mm"); }
        catch { return "时间未知"; }
    }
    void DrawRows(Rect area, float scale, GUIStyle body, GUIStyle muted, float gap) {
        float width = area.width - 18;
        float pad = Mathf.Max(8, 12 * scale);
        var names = new string[5]; var summaries = new string[5]; var versions = new string[5]; var heights = new float[5];
        float total = 0;
        for (int i = 0; i < 5; i++) {
            var meta = rows[i].head?.meta;
            names[i] = $"{i + 1:00}   " + (meta?.name ?? rows[i].error ?? "空槽位");
            summaries[i] = meta == null ? (rows[i].error == null ? "可新建 · 暂无存档" : "不可加载 · 可确认覆盖") :
                $"{SavedTime(meta)}   第 {meta.layer} 层 · {meta.playerCount} 人";
            versions[i] = meta == null ? (load ? "请选择已有存档" : "选择后输入名称") : $"{meta.modVersion} / {meta.buildTag} · 可覆盖";
            heights[i] = pad * 2 + MenuDialogUI.TextHeight(names[i], body, width - pad * 2) +
                MenuDialogUI.TextHeight(summaries[i], muted, width - pad * 2) + MenuDialogUI.TextHeight(versions[i], muted, width - pad * 2);
            total += heights[i] + gap * .6f;
        }
        scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, width, total));
        try {
            float y = 0;
            for (int i = 0; i < 5; i++) {
                var row = rows[i]; var meta = row.head?.meta;
                var card = new Rect(0, y, width, heights[i]);
                bool usable = transferSource ? meta != null : !load || meta != null;
                if (selected == i + 1) {
                    MenuDialogUI.Box(card, new Color(.13f, .12f, .09f), MenuDialogUI.Accent);
                    MenuDialogUI.Fill(new Rect(card.x, card.y, 3, card.height), MenuDialogUI.Accent);
                }
                bool click = MenuDialogUI.Button(card, "", scale, usable, selected == i + 1);
                if (selected == i + 1) MenuDialogUI.Fill(new Rect(card.x, card.y, 3, card.height), MenuDialogUI.Accent);
                var textArea = new Rect(card.x + pad, card.y + pad, card.width - pad * 2, card.height - pad * 2);
                var nameStyle = usable ? body : muted;
                float line = MenuDialogUI.Label(textArea, textArea.y, names[i], nameStyle);
                line = MenuDialogUI.Label(textArea, line, summaries[i], muted);
                MenuDialogUI.Label(textArea, line, versions[i], muted);
                if (click) {
                    selected = i + 1; confirmed = false; error = ""; detailsScroll = Vector2.zero;
                    name = meta?.name ?? $"第{WorldGeneration.world?.biomeDepth ?? 1}层存档";
                }
                y += heights[i] + gap * .6f;
            }
        } finally { GUI.EndScrollView(); }
    }
    void DrawDetails(Rect area, float scale, GUIStyle body, GUIStyle muted, float gap) {
        MenuDialogUI.Box(area, new Color(.04f, .045f, .06f), new Color(.27f, .29f, .32f));
        float pad = Mathf.Max(8, 14 * scale);
        GUILayout.BeginArea(new Rect(area.x + pad, area.y + pad, area.width - pad * 2, Mathf.Max(1, area.height - pad * 2)));
        try {
            detailsScroll = GUILayout.BeginScrollView(detailsScroll);
            try {
                GUILayout.Label(selected == 0 ? "存档信息" : $"槽位 {selected:00}", MenuDialogUI.Text(scale, 1.1f));
                GUILayout.Space(gap);
                if (selected == 0) {
                    GUILayout.Label(transferSource ? "选择一个已有存档发送给对方。" : transferReceive ? "选择一个槽位保存对方发送的存档。\n已有存档需要确认后才会覆盖。" : load ? "选择一个已有存档，查看详情。\n空槽位无法加载。" : "选择一个槽位保存当前旅程。\n已有存档需再次确认后才会覆盖。", body);
                } else {
                    var row = rows[selected - 1]; var meta = row.head?.meta;
                    GUILayout.Label(meta?.name ?? row.error ?? "空槽位", body);
                    if (meta != null) {
                        GUILayout.Label($"保存时间：{SavedTime(meta, true)}\n层数：{meta.layer}   玩家：{meta.playerCount}\n主机：{meta.hostName}", muted);
                        GUILayout.Space(gap);
                        GUILayout.Label($"模组版本：{meta.modVersion}\n构建：{meta.buildTag}", muted);
                    }
                    GUILayout.Space(gap);
                    if (!load && !transferSource && !transferReceive) {
                        GUILayout.Label("存档名称", body);
                        var field = MenuDialogUI.Text(scale, 1, Color.white, false);
                        field.normal.background = GUI.skin.textField.normal.background;
                        field.focused.background = GUI.skin.textField.focused.background;
                        field.padding = new RectOffset(8, 8, 4, 4);
                        string edited = GUILayout.TextField(name, 64, field, GUILayout.Height(Mathf.Max(32, body.fontSize * 1.9f)));
                        if (edited != name) { name = edited; confirmed = false; }
                        GUILayout.Label("最多 24 字；非法字符会自动去除。", muted);
                    } else if ((load || transferReceive) && meta != null && (meta.modVersion != opened.Version || meta.buildTag != opened.Build))
                        GUILayout.Label("版本或构建与本机不同，可能导致不同步。确认后仍可加载。", MenuDialogUI.Text(scale, .9f, MenuDialogUI.Accent));
                    if (confirmed) {
                        GUILayout.Space(gap);
                        string confirmText = transferReceive ? $"确认覆盖「{meta?.name ?? row.error}」？\n点击下方“确认覆盖并保存”后提交。" : $"确认覆盖「{meta?.name ?? row.error}」？\n点击下方“确认覆盖并保存”后提交。";
                        GUILayout.Label(confirmText, MenuDialogUI.Text(scale, 1, MenuDialogUI.Accent));
                    }
                }
                if (!string.IsNullOrEmpty(error)) { GUILayout.Space(gap); GUILayout.Label(error, MenuDialogUI.Text(scale, 1, MenuDialogUI.Accent)); }
            } finally { GUILayout.EndScrollView(); }
        } finally { GUILayout.EndArea(); }
    }

    void Submit() {
        if (selected < 1 || selected > rows.Length || accept == null) return;
        var row = rows[selected - 1];
        if ((load || transferSource) && row.head == null) { error = "请选择已有存档。"; return; }
        if (!load && !transferSource && !transferReceive) {
            try { name = SaveSlotStore.CleanName(name); }
            catch (ArgumentException ex) { error = ex.Message; return; }
        }
        if (!confirmed && (transferReceive || (!load && !transferSource)) &&
            (row.head != null || row.error != null)) { confirmed = true; return; }
        var action = accept;
        var oldContext = opened;
        var oldMenu = menu;
        var oldWorld = world;
        bool single = solo;
        int slot = selected;
        string title = name;
        Close();
        service.NextFrame(() => {
            if (!Current(oldContext, oldWorld, oldMenu)) return;
            try {
                if (row.error == null && service.Store(single).Read(slot)?.generation != row.head?.generation)
                    throw new InvalidOperationException("槽位已更新，请重新选择。");
                action(slot, title);
            } catch (Exception e) { service.Report(single, "存档操作失败，请重新选择。", e); }
        });
    }
}
