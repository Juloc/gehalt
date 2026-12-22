using Base.Accounts;
using Base.Core;
using Base.Service;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>The events of the person's history in order, each with the profile in force after it, what it changed and the figures. The statement names the owner (DATA-03).</summary>
[ServiceEndpoint("GET", "/api/salary/history")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadHistory : Service<None, IReadOnlyList<HistoryEntryView>>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<IReadOnlyList<HistoryEntryView>>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.Ct, c.UserId);
        return ProfileHistory.BuildEntries(rows, c.UserId).Select(SalaryRows.View).ToList();
    }
}

/// <summary>Adds an event: its patch is the difference to the profile in force at that date (everything for the first). The history line <c>history.added</c> is in the same commit; it holds the kind and the id, never an amount or the title.</summary>
[ServiceEndpoint("POST", "/api/salary/history")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class AddHistoryEvent(AuditStore audit) : Service<NewHistoryEvent, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(NewHistoryEvent input) => input.Clean().Check.Error;

    protected override async ValueTask<Result<Guid>> Run(Call<NewHistoryEvent> c)
    {
        var (type, title, note, _) = c.In.Clean();
        var profile = c.In.Profile with { TaxYear = null };          // the year always comes from the date
        if (SalaryRows.CheckProfile(profile, c.In.EffectiveDate.Year, "history.profile_invalid") is { } error) return error;
        var rows = await c.Tx.QueryAsync(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.Ct, c.UserId);
        var id = Ids.New();
        var sequence = SalaryRows.NextSequence(rows, c.In.EffectiveDate);
        System.Text.Json.Nodes.JsonObject? patch = null;
        if (SalaryRows.Guard(() => patch = ProfileHistory.CreatePatch(rows, c.In.EffectiveDate, profile), "history.profile_invalid") is { } broken) return broken;
        var added = new RawHistoryRow(id, c.In.EffectiveDate, sequence, type, title, note, patch!, DateTimeOffset.MaxValue, DateTimeOffset.MaxValue);
        if (SalaryRows.CheckChain(rows.Append(added)) is { } chain) return chain;
        await c.Tx.ExecAsync("""
            insert into history_events (id, user_id, effective_date, sort_order, event_type, title, note, patch)
            values ($1, $2, $3, $4, $5, $6, $7, $8::jsonb)
            """, c.Ct, id, c.UserId, c.In.EffectiveDate, sequence, type, title, note, patch!.ToJsonString(ProfileHistory.JsonOptions));
        await audit.AddAsync(c.Tx, c.Caller.Name, "history.added", c.Client.Address, $"eventType={type} id={id:D}", c.Ct);
        return id;
    }
}

/// <summary>Changes an event of the person: only what was changed is merged into its own patch, so later events keep theirs. An id of somebody else's is "not found" and changes nothing.</summary>
[ServiceEndpoint("PUT", "/api/salary/history/{id}")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class UpdateHistoryEvent(AuditStore audit, TimeProvider time) : Service<HistoryEventChange, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(HistoryEventChange input) => input.Clean().Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<HistoryEventChange> c)
    {
        var (type, title, note, _) = c.In.Clean();
        var rows = await c.Tx.QueryAsync(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.Ct, c.UserId);
        if (rows.All(r => r.Id != c.In.Id)) return Error.NotFound();
        var profile = c.In.Profile with { TaxYear = null };          // the year always comes from the date
        HistoryPatchUpdate? update = null;
        if (SalaryRows.Guard(() => update = ProfileHistory.UpdatePatch(rows, c.UserId, c.In.Id, c.In.EffectiveDate, profile), "history.profile_invalid") is { } error) return error;
        if (update is null) return Error.NotFound();
        var others = rows.Where(r => r.Id != c.In.Id).ToList();
        var current = rows.First(r => r.Id == c.In.Id);
        // an edit that keeps the date keeps the place among the events of that day
        var sequence = current.EffectiveDate == c.In.EffectiveDate ? current.Sequence : SalaryRows.NextSequence(others, c.In.EffectiveDate);
        var edited = current with { EffectiveDate = c.In.EffectiveDate, Sequence = sequence, Patch = update.Patch };
        if (SalaryRows.CheckChain(SalaryRows.Promoted(others, update.Promotion).Append(edited)) is { } chain) return chain;
        var changed = await c.Tx.ExecAsync("""
            update history_events set effective_date = $3, event_type = $4, title = $5, note = $6, patch = $7::jsonb, updated_at = $8, sort_order = $9
            where id = $1 and user_id = $2
            """, c.Ct, c.In.Id, c.UserId, c.In.EffectiveDate, type, title, note, update.Patch.ToJsonString(ProfileHistory.JsonOptions), time.GetUtcNow(), sequence);
        if (changed != 1) return Error.NotFound();
        if (update.Promotion is { } promotion)
            await c.Tx.ExecAsync(SalaryRows.PromoteSql, c.Ct, promotion.Id, c.UserId, promotion.PatchJson, time.GetUtcNow());
        await audit.AddAsync(c.Tx, c.Caller.Name, "history.updated", c.Client.Address, $"eventType={type} id={c.In.Id:D}", c.Ct);
        return new None();
    }
}

/// <summary>Deletes an event. When it was the first, the next one gets the full patch and becomes the baseline (as FullWorth does), in the same transaction. Dangerous, so it is never freed.</summary>
[ServiceEndpoint("DELETE", "/api/salary/history/{id}")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class DeleteHistoryEvent(AuditStore audit, TimeProvider time) : Service<HistoryEventRef, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<HistoryEventRef> c)
    {
        var rows = await c.Tx.QueryAsync(SalaryRows.HistorySql, SalaryRows.ReadHistory, c.Ct, c.UserId);
        if (rows.All(r => r.Id != c.In.Id)) return Error.NotFound();
        HistoryPromotion? promotion = null;
        if (SalaryRows.Guard(() => promotion = ProfileHistory.PromotionOnDelete(rows, c.UserId, c.In.Id), "history.profile_invalid") is { } broken) return broken;
        if (SalaryRows.CheckChain(SalaryRows.Promoted(rows.Where(r => r.Id != c.In.Id), promotion)) is { } chain) return chain;
        if (await c.Tx.ExecAsync("delete from history_events where id = $1 and user_id = $2", c.Ct, c.In.Id, c.UserId) != 1) return Error.NotFound();
        if (promotion is not null)
            await c.Tx.ExecAsync(SalaryRows.PromoteSql, c.Ct, promotion.Id, c.UserId, promotion.PatchJson, time.GetUtcNow());
        await audit.AddAsync(c.Tx, c.Caller.Name, "history.deleted", c.Client.Address, $"id={c.In.Id:D}", c.Ct);
        return new None();
    }
}
