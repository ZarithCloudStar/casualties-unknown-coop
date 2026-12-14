#if FULLGAME
using System;
using System.Collections.Generic;
using System.Linq;

namespace Together;

// Selection is a preview. Only the footer can commit a choice.
internal sealed class SlotPicker {
    internal enum Mode { Load, Save, Send, Receive }
    internal readonly Mode Page;
    internal readonly SlotHead[] Rows;
    internal SlotHead Selected { get; private set; }
    internal bool Confirming { get; private set; }
    internal string Name { get; private set; }
    internal bool Transfer => Page is Mode.Send or Mode.Receive;
    internal bool Writing => Page is Mode.Save or Mode.Receive;
    internal bool CanSubmit => Writing || Selected != null;
    internal int RowCount => Rows.Length + (Writing ? 1 : 0);
    internal SlotHead RowAt(int index) => Writing ? index == 0 ? null : Rows[index - 1] : Rows[index];

    // SavedRunView is 623 x 138 in the 641-wide 1.1 save menu.
    internal const float ListWidth = 641, RowHeight = 138;
    internal float ContentHeight => RowCount * RowHeight;
    internal static float RowY(int index) => -(index + .5f) * RowHeight;

    internal SlotPicker(Mode page, IEnumerable<SlotHead> entries) {
        Page = page;
        Rows = entries.OrderByDescending(h => h.meta.savedAtUnix).ThenBy(h => h.slot).ToArray();
        Select(Writing ? null : Rows.FirstOrDefault());
    }
    internal void Select(SlotHead head) {
        Selected = head;
        Confirming = false;
        Name = head?.meta.name ?? "";
    }
    internal void Edit(string value) {
        if (Name == value) return;
        Name = value;
        Confirming = false;
    }
    internal bool Submit(SaveSlotStore store, out int slot, out string name) {
        slot = 0;
        name = null;
        if (!CanSubmit) return false;
        if (Writing && Selected != null && !Confirming) {
            Confirming = true;
            return false;
        }
        if (Selected != null && store.Read(Selected.slot)?.destination != Selected.destination)
            throw new InvalidOperationException("存档已变更，请重新打开列表。");
        slot = Selected?.slot ?? store.Next;
        name = string.IsNullOrWhiteSpace(Name) ? Selected?.meta.name ?? DateTime.Now.ToString("yyyy-MM-dd HH:mm") : Name;
        return true;
    }
}
#endif
