using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>
/// "Änderung eintragen": the values in force, to change and save as an event of the history (the pay day goes to the profile). The new and the edit page differ only in their address and in which event they stand on.
/// Everything the form does not show stays as the profile has it.
/// </summary>
public abstract class HistoryFormPage(ReadHistory history, ReadProfile profile, AddHistoryEvent add, UpdateHistoryEvent update, SaveProfile saveProfile, Zones zones, TimeProvider time) : Page
{
    private const string FormId = "entry";

    private IReadOnlyList<HistoryEntryView> _events = [];
    private ProfileView _saved = new(null, null, null);
    private HistoryEntryView? _entry;
    private DateOnly _today;

    private async ValueTask<bool> Read(PageContext c)
    {
        _today = SalaryRows.Today(c.Caller!, zones, time);
        var events = await c.Run(history, default);
        if (!events.Ok) { c.Fail(events.Error!); return false; }
        _events = events.Value;
        var saved = await c.Run(profile, default);
        if (!saved.Ok) { c.Fail(saved.Error!); return false; }
        _saved = saved.Value;
        if (c.Route("id") is null) return true;
        // the history holds the person's own events only, so an id of somebody else's is not found
        _entry = _events.FirstOrDefault(e => e.Id == c.RouteGuid("id"));
        if (_entry is null) { c.Fail(Error.NotFound()); return false; }
        return true;
    }

    /// <summary>The profile the form stands on: the event's own, else the one in force on <paramref name="date"/> (the first one for a day before it), else the saved one.</summary>
    private CompensationProfileInput Before(DateOnly date) =>
        _entry?.Profile
        ?? _events.LastOrDefault(e => e.EffectiveDate <= date)?.Profile
        ?? _events.FirstOrDefault()?.Profile
        ?? _saved.Profile
        ?? new CompensationProfileInput("Gehalt", 0m);

    public override async ValueTask Load(PageContext c) => await Read(c);

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        if (!await Read(c)) return PageResult.Fail(Error.NotFound());
        if (!DateOnly.TryParseExact(form.Get("effectiveDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return PageResult.From(new Error(ErrorKind.Invalid, "invalid", "The date is missing.", new Dictionary<string, string> { ["effectiveDate"] = Validator.NotValid }));
        var fields = new SalaryFields(
            form.Get(SalaryFields.GrossName), form.Get(SalaryFields.PaymentsName), form.Get(SalaryFields.BonusName), form.Get(SalaryFields.PayDayName), form.Get(SalaryFields.TaxClassName),
            form.Get(SalaryFields.StateName), form.Get(SalaryFields.ChildrenName), form.Get(SalaryFields.HealthName), form.Get(SalaryFields.ChurchName) == "1",
            form.Get(SalaryFields.PensionName), form.Get(SalaryFields.PensionEmployerName));
        var (next, payDay, errors) = fields.Apply(Before(date));
        if (errors.Count > 0) return PageResult.From(new Error(ErrorKind.Invalid, "invalid", "A field is not valid.", errors));

        var (type, title, note) = (form.Get("eventType"), form.Get("title"), form.Get("note"));
        if (_entry is null)
        {
            var added = await c.Run(add, new NewHistoryEvent(date, type, title, note, next));
            if (!added.Ok) return PageResult.From(added.Error!);
        }
        else
        {
            var changed = await c.Run(update, new HistoryEventChange(_entry.Id, date, type, title, note, next));
            if (!changed.Ok) return PageResult.From(changed.Error!);
        }

        // the saved profile is the one in force today: a change to an old event (or one to come) must not put its values there
        var today = _events.LastOrDefault(e => e.EffectiveDate <= _today && e.Id != _entry?.Id);
        var inForce = date <= _today && (today is null || date >= today.EffectiveDate) ? next : today?.Profile ?? next;
        var saved = await c.Run(saveProfile, new SaveProfileInput(inForce, payDay));
        if (!saved.Ok) return PageResult.From(saved.Error!);
        return PageResult.Redirect(_entry is null ? "/" : "/history", "hint.saved");
    }

    public override void Define(PageBody page)
    {
        var date = _entry?.EffectiveDate ?? _today;
        var p = Before(date);
        var action = _entry is null ? "/history/new" : "/history/" + _entry.Id;
        var title = _entry is null ? "sal.add_change" : "sal.edit_change";
        page.Title(title).Back(_entry is null ? "/" : "/history");

        var type = _entry?.EventType ?? (_events.Count == 0 ? "job" : "salary");
        var about = new Card("sal.card_change",
            new FormControl("effectiveDate", "sal.date", Form, ControlKind.Date, start: date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Required(),
            new FormSelect("eventType", "sal.col.type", Form, [.. NewHistoryEvent.EventTypes.Select(t => new Choice(t, "sal.type." + t))], type),
            new FormControl("title", "sal.title", Form, maxLength: 160, start: _entry?.Title ?? "").Required(),
            new FormControl("note", "sal.note", Form, ControlKind.Multiline, 1000, _entry?.Note ?? ""));
        page.Add(new Form(action,
            new PanelRow(
                (1, Parts.Stack(about, SalaryFieldCards.Salary(Form, p, _saved.PayDay ?? 28))),
                (1, Parts.Stack(SalaryFieldCards.Tax(Form, p, date.Year), SalaryFieldCards.Extras(Form, p))))) { Id = FormId });

        List<IComponent> actions =
        [
            new LinkButton(_entry is null ? "/" : "/history", "common.cancel", ButtonKind.Quiet) { IconName = Ic.X },
            new Button("common.save", ButtonKind.Primary) { FormId = FormId, IconName = Ic.Check },
        ];
        if (_entry is not null) actions.Insert(0, new LinkButton($"/history/{_entry.Id}/delete", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash });
        page.Add(new ActionBar(null, null, [.. actions]) { Pill = true });
    }
}

// the post reads the history and the profile, writes the event and the pay day: four calls
[Page("/history/new", "salary.write")]
[Budget(Calls = 4, Trips = 6)]
public sealed class HistoryNewPage(ReadHistory history, ReadProfile profile, AddHistoryEvent add, UpdateHistoryEvent update, SaveProfile saveProfile, Zones zones, TimeProvider time)
    : HistoryFormPage(history, profile, add, update, saveProfile, zones, time);

[Page("/history/{id:guid}", "salary.write")]
[Budget(Calls = 4, Trips = 6)]
public sealed class HistoryEditPage(ReadHistory history, ReadProfile profile, AddHistoryEvent add, UpdateHistoryEvent update, SaveProfile saveProfile, Zones zones, TimeProvider time)
    : HistoryFormPage(history, profile, add, update, saveProfile, zones, time);

/// <summary>The question before an event is deleted for good. The event is found in the person's own history, so another person's is 404 here and for the post.</summary>
[Page("/history/{id:guid}/delete", "salary.write", MaxBody = 4096)]
public sealed class HistoryDeletePage(ReadHistory history, DeleteHistoryEvent delete) : Page
{
    private HistoryEntryView? _entry;

    public override async ValueTask Load(PageContext c)
    {
        var events = await c.Run(history, default);
        if (!events.Ok) { c.Fail(events.Error!); return; }
        _entry = events.Value.FirstOrDefault(e => e.Id == c.RouteGuid("id"));
        if (_entry is null) c.Fail(Error.NotFound());
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(delete, new HistoryEventRef(c.RouteGuid("id") ?? Guid.Empty));
        return result.Ok ? PageResult.Redirect("/history", "hint.deleted") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("sal.delete_title").AddDialog(new Confirm("sal.delete_title", "sal.delete_text", "title", _entry!.Title, "common.delete", $"/history/{_entry.Id}/delete", $"/history/{_entry.Id}") { IconName = Ic.Trash });
}
