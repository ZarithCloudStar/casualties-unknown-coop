#if FULLGAME
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Together;

// The native list lives on its own canvas. The right pane and footer stay
// in IMGUI, in screen pixels, so neither renderer paints over the other.
internal sealed class OfficialSaveList : IDisposable {
    // SavedRunView is a prefab asset, not a child of the main menu scene.
    // Keep the asset referenced for Save & Exit after PreRunScript is gone.
    static GameObject cachedPrefab;
    internal static void RememberPrefab() {
        if (PreRunScript.instance != null && PreRunScript.instance.savePrefab != null)
            cachedPrefab = PreRunScript.instance.savePrefab;
    }

    GameObject canvas, previousFocus;
    RectTransform list, marker;
    readonly SlotPicker picker;
    readonly Action<SlotHead> select;
    internal bool Alive => canvas != null;

    internal OfficialSaveList(SlotPicker picker, Action<SlotHead> select) {
        this.picker = picker;
        this.select = select;
        try {
            RememberPrefab();
            if (cachedPrefab == null && picker.RowCount != 0)
                throw new InvalidOperationException("未找到游戏的存档条，请返回主菜单重试。");
            canvas = new GameObject("Coop save picker", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
            canvas.SetActive(false);
            var overlay = canvas.GetComponent<Canvas>();
            overlay.renderMode = RenderMode.ScreenSpaceOverlay;
            overlay.sortingOrder = short.MaxValue;
            var shield = Panel(canvas.transform, "Input shield", new Color(0, 0, 0, .5f));
            shield.SetStretch();
            list = Panel(canvas.transform, "Multiplayer saves", new Color(.025f, .03f, .045f));
            list.anchorMin = list.anchorMax = list.pivot = Vector2.up;
            BuildScroll();
            var events = EventSystem.current;
            if (events != null) {
                previousFocus = events.currentSelectedGameObject;
                events.SetSelectedGameObject(null);
            }
        } catch {
            Dispose();
            throw;
        }
    }

    static RectTransform Child(Transform parent, string name) {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        return rect;
    }

    static RectTransform Panel(Transform parent, string name, Color color) {
        var rect = Child(parent, name);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = true;
        return rect;
    }

    void BuildScroll() {
        const float trackWidth = 18;
        var viewport = Child(list, "Viewport");
        viewport.SetStretch(right: trackWidth);
        viewport.gameObject.AddComponent<RectMask2D>();
        var content = Child(viewport, "Save content");
        content.anchorMin = content.anchorMax = content.pivot = new Vector2(.5f, 1);
        content.sizeDelta = new Vector2(1, picker.ContentHeight);
        content.anchoredPosition = Vector2.zero;

        var track = Panel(list, "Scroll track", new Color(.09f, .1f, .12f));
        track.anchorMin = Vector2.right;
        track.anchorMax = Vector2.one;
        track.pivot = Vector2.right;
        track.sizeDelta = new Vector2(trackWidth, 0);
        track.anchoredPosition = Vector2.zero;
        var handle = Panel(track, "Handle", MenuDialogUI.Muted);
        handle.SetStretch();
        var bar = track.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        bar.handleRect = handle;
        bar.targetGraphic = handle.GetComponent<Image>();
        bar.navigation = new Navigation { mode = Navigation.Mode.None };

        var scroll = list.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = SlotPicker.RowHeight * .65f;
        scroll.verticalScrollbar = bar;
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        if (picker.RowCount == 0) return;
        marker = Panel(content, "Selection", MenuDialogUI.Accent);
        marker.GetComponent<Image>().raycastTarget = false;
        marker.anchorMin = marker.anchorMax = new Vector2(.5f, 1);
        marker.sizeDelta = new Vector2(4, SlotPicker.RowHeight - 6);
        for (int i = 0; i < picker.RowCount; i++) AddRow(content, i, picker.RowAt(i));
        marker.SetAsLastSibling();
    }

    void AddRow(RectTransform content, int index, SlotHead head) {
        var row = Object.Instantiate(cachedPrefab, content, false);
        var rect = (RectTransform)row.transform;
        rect.anchoredPosition = new Vector2(0, SlotPicker.RowY(index));
        var button = row.GetComponent<Button>();
        // Replace the entire event, including serialized calls. Never bind a
        // path or invoke the single-player load action on a preview click.
        button.onClick = new Button.ButtonClickedEvent();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => {
            select(head);
            Mark(rect);
        });
        if (head == picker.Selected) Mark(rect);
        Bind(rect, head);
    }

    void Mark(RectTransform row) =>
        marker.anchoredPosition = new Vector2(-row.rect.width / 2 + 2, row.anchoredPosition.y);

    static void Bind(RectTransform row, SlotHead head) {
        TMP_Text Label(int child) => row.GetChild(child).GetComponent<TMP_Text>();
        var icon = row.GetChild(0).GetComponent<Image>();
        var data = head?.preview;
        Label(6).enabled = data?.Cheated == true;
        if (head == null) {
            icon.enabled = false;
            Label(2).text = "+";
            Label(3).text = "新建多人存档";
            Label(4).text = Label(5).text = "";
            return;
        }
        int layer = (data?.Biome ?? head.meta.layer) + 1;
        icon.sprite = Resources.Load<Sprite>("BiomeIcon/" + layer);
        Label(2).text = layer.ToString();
        if (data == null) {
            Label(3).text = $"槽位 {head.slot:00} · 预览不可用";
            Label(4).text = Label(5).text = "—";
            return;
        }
        Label(3).text = Locale.GetOther(string.Format("char{0}short", data.Character)) + "<color=#888888>-#" + data.CharacterId;
        Label(4).text = data.Duration;
        Label(5).text = Mathf.RoundToInt(Units.ConvertDistance(data.Distance)) + Units.DistanceUnit(false);
    }

    internal void Place(Rect area) {
        float scale = area.width / SlotPicker.ListWidth;
        list.localScale = new Vector3(scale, scale, 1);
        list.sizeDelta = new Vector2(SlotPicker.ListWidth, area.height / scale);
        list.anchoredPosition = new Vector2(area.x, -area.y);
        if (!canvas.activeSelf) canvas.SetActive(true);
    }

    internal bool AllowEvents(EventSystem events, bool visible) {
        if (canvas == null) return false;
        if (!visible) canvas.SetActive(false);
        if (!canvas.activeInHierarchy) return false;
        // A raycast shield does not intercept submit on a focused native button.
        var focused = events.currentSelectedGameObject;
        if (focused != null && !focused.transform.IsChildOf(canvas.transform))
            events.SetSelectedGameObject(null);
        return true;
    }

    public void Dispose() {
        if (canvas == null) return;
        canvas.SetActive(false);
        Object.Destroy(canvas);
        var events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject == null && previousFocus != null && previousFocus.activeInHierarchy)
            events.SetSelectedGameObject(previousFocus);
        canvas = null;
    }
}
#endif
