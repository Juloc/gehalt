using Base.Ui;

namespace Gehalt.Items;

/// <summary>
/// The panel of one entry beside the list (decision 421): its state and day, its note and, for a person who may write, the buttons of the entry. ONE builder for two ways in: the page of the list writes it when its address says
/// <c>?panel=&lt;id&gt;</c> (what works without script, PAGE-01), and <see cref="ItemPanelPart"/> answers it as a fragment when a click on a row asks for it. Both read the entry with the same service and the same permission.
/// </summary>
internal static class ItemPanel
{
    private sealed class Facts(ItemRow item) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Dl); h.Class("facts"u8);
            h.Open(Tag.Dt); h.T("items.col.state"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); Badge.Write(ref h, ItemWords.State(item.Done), ItemWords.BadgeKind(item.Done)); h.Close(Tag.Dd);
            h.Open(Tag.Dt); h.T("items.created"); h.Close(Tag.Dt);
            h.Open(Tag.Dd); h.Moment(item.CreatedAt); h.Close(Tag.Dd);
            if (item.Due is { } due) { h.Open(Tag.Dt); h.T("items.col.due"); h.Close(Tag.Dt); h.Open(Tag.Dd); h.Text(due.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Dd); }
            h.Close(Tag.Dl);
        }
    }

    private static string ToggleText(bool done) { if (done) return "items.mark_open"; return "items.tick"; }

    /// <param name="closeHref">The list without the panel: the address of the close link (the script closes without a page change).</param>
    /// <param name="next">Where a button's form returns to: the list with this panel open.</param>
    public static SidePanel Build(ItemRow item, bool canWrite, string closeHref, string next)
    {
        IComponent note = item.Note.Length > 0 ? new El(Tag.P, new Text(item.Note)).Class("pre") : new El(Tag.P, new T("items.no_note")).Class("muted");
        IComponent? foot = null;
        if (canWrite)
        {
            var toggle = new Form($"/items/{item.Id}/done", new HiddenField("next", next), new HiddenField("done", item.Done ? "0" : "1"),
                new Button(ToggleText(item.Done), ButtonKind.Outline) { IconName = item.Done ? Ic.Refresh : Ic.Check }) { Layout = "" };
            foot = new El(Tag.Div,
                new LinkButton($"/items/{item.Id}/edit", "common.edit", ButtonKind.Primary) { IconName = Ic.Edit },
                toggle,
                new LinkButton($"/items/{item.Id}/delete", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash, IconOnly = true }).Class("cluster").Class("between");
        }
        return new SidePanel(closeHref, new Facts(item), note) { Title = item.Title, Foot = foot };
    }
}

/// <summary>The panel of an entry as a part: the answer to a click on a row of the list (script). The same permission as the list; another person's entry is 404 (DATA-03, in <see cref="ReadItem"/>).</summary>
[Part("/items/{id:guid}/panel", "items.read")]
public sealed class ItemPanelPart(ReadItem read) : Part
{
    private ItemRow _item = new(Guid.Empty, "", "", false, default);
    private bool _canWrite;

    public override string? TitleKey => "items.title";

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("items.write");
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _item = result.Value;
    }

    public override IComponent Define() => ItemPanel.Build(_item, _canWrite, "/", "/?panel=" + _item.Id);
}
