using Base.Accounts;
using Base.Core;
using Base.Service;
using Gehalt.Engine;

namespace Gehalt.Salary;

/// <summary>The profile of the person with the day of the salary payment; an empty profile (null) while nothing is saved. The statement names the owner (DATA-03).</summary>
[ServiceEndpoint("GET", "/api/salary/profile")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadProfile : Service<None, ProfileView>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<ProfileView>> Run(Call<None> c)
    {
        var rows = await c.Sql.QueryAsync(SalaryRows.ProfileSql, SalaryRows.ReadProfile, c.Ct, c.UserId);
        return rows.Count == 0 ? new ProfileView(null, null, null) : new ProfileView(rows[0].Profile, rows[0].PayDay, rows[0].UpdatedAt);
    }
}

/// <summary>
/// Stores the profile of the person. It is validated by running the engine once for the tax year of today (an <see cref="ArgumentException"/> is the error <c>profile.invalid</c> with the field); what is stored is
/// the profile as given without a <c>taxYear</c>. The history line <c>profile.updated</c> is written in the same transaction and holds no amount.
/// </summary>
[ServiceEndpoint("PUT", "/api/salary/profile")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class SaveProfile(Zones zones, TimeProvider time, AuditStore audit) : Service<SaveProfileInput, ProfileView>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(SaveProfileInput input) => input.Check().Error;

    protected override async ValueTask<Result<ProfileView>> Run(Call<SaveProfileInput> c)
    {
        var today = SalaryRows.Today(c.Caller, zones, time);
        var profile = c.In.Profile with { TaxYear = null };          // the year is set when figures are computed
        if (SalaryRows.CheckProfile(profile, today.Year, "profile.invalid") is { } error) return error;
        var now = time.GetUtcNow();
        await c.Tx.ExecAsync("""
            insert into profiles (user_id, payload, pay_day, updated_at) values ($1, $2::jsonb, $3::smallint, $4)
            on conflict (user_id) do update set payload = excluded.payload, pay_day = excluded.pay_day, updated_at = excluded.updated_at
            """, c.Ct, c.UserId, SalaryRows.Json(profile), c.In.PayDay, now);
        await audit.AddAsync(c.Tx, c.Caller.Name, "profile.updated", c.Client.Address, null, c.Ct);
        return new ProfileView(profile, c.In.PayDay, now);
    }
}
