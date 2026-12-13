using System.Globalization;

namespace Gehalt.Engine;

/// <summary>
/// The change log: every confirmed state against the one before. Only the state is stored; "what changed" is always a result of the calculation, and the "before" is the confirmed state before, never something typed in. Newest first.
/// Port of FullWorth's log with the field order and the rules unchanged; there is no text in logic (I18N-01), so the badge and the title are codes and structures and the values are raw with a unit.
/// </summary>
public static class ContractChangeLog
{
    public static IReadOnlyList<ContractEvent> Build(IReadOnlyList<ContractStateView> states)
    {
        var ordered = states.OrderBy(x => x.State.ValidFrom).ThenBy(x => x.ConfirmedAt).ToList();
        var events = new List<ContractEvent>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
            events.Add(EventFor(ordered[i], i == 0 ? null : ordered[i - 1].State));
        events.Reverse();
        return events;
    }

    private static ContractEvent EventFor(ContractStateView view, ContractStateWrite? before)
    {
        var now = Fields(view.State);
        var then = before is null ? null : Fields(before).ToDictionary(x => x.Key, x => (x.Unit, x.Value));
        var units = now.ToDictionary(x => x.Key, x => x.Unit);
        var changed = new List<ContractFieldChange>();
        var unchanged = new List<ContractFieldValue>();
        foreach (var (key, unit, value) in now)
        {
            var old = then is not null && then.TryGetValue(key, out var previous) ? previous.Value : null;
            if (then is not null && old == value) { if (value is not null) unchanged.Add(new(key, unit, value)); }
            else if (value is not null || old is not null) changed.Add(new(key, unit, old, value, key == "gross" ? Percent(before, view.State) : null));
        }
        // a field that the state before had and this one has not any more stands as changed (new: none)
        if (then is not null)
            foreach (var (key, previous) in then.Where(x => x.Value.Value is not null && !units.ContainsKey(x.Key)))
                changed.Add(new(key, previous.Unit, previous.Value, null, null));

        return new ContractEvent(view.Id, view.State.ValidFrom, view.State.Kind, Badge(view.State, before, changed),
            new ContractTitle(view.State.Kind, Clean(view.State.Employer), before is null), changed, unchanged, view.ConfirmedAt, view.DocumentId);
    }

    private static string Badge(ContractStateWrite state, ContractStateWrite? before, IReadOnlyList<ContractFieldChange> changed)
    {
        if (before is null) return "start";
        if (state.GrossMonthly > before.GrossMonthly) return "raise";
        if (state.GrossMonthly < before.GrossMonthly) return "salary_change";
        if (changed.Any(x => x.Key is "hours" or "vacation")) return "worktime";
        if (changed.Any(x => x.Key is "car" or "bav")) return "benefits";
        return state.Kind == ContractKinds.Addendum ? "addendum" : "change";
    }

    private static decimal? Percent(ContractStateWrite? before, ContractStateWrite now) =>
        before is { GrossMonthly: > 0 } ? Math.Round((now.GrossMonthly - before.GrossMonthly) / before.GrossMonthly * 100m, 1) : null;

    // the fields in the order they are shown; null means "not given"; a key of an extra field is "extra:" and its label
    private static List<(string Key, string Unit, string? Value)> Fields(ContractStateWrite s)
    {
        var fields = new List<(string, string, string?)>
        {
            ("gross", "money", Number(s.GrossMonthly)),
            ("hours", "hours", s.WeeklyHours is { } h ? Number(h) : null),
            ("vacation", "days", s.VacationDays is { } v ? Number(v) : null),
            ("car", "bool", s.CompanyCar ? "true" : "false"),
            ("bav", "money", s.BavEmployerShare is { } b ? Number(b) : null),
            ("notice", "text", Clean(s.NoticePeriod)),
            ("employer", "text", Clean(s.Employer)),
            ("position", "text", Clean(s.Position))
        };
        foreach (var extra in s.Extras ?? []) fields.Add(($"extra:{extra.Label}", "text", Clean(extra.Value)));
        return fields;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The raw value: invariant, at most two decimals, no group separator ("5000", "37.5").</summary>
    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
