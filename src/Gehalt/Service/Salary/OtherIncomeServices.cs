using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Gehalt.Salary;

/// <summary>The suggested kinds of other income for a picker; the stored kind is free text folded to a slug. Nothing of a person's data is read.</summary>
[ServiceEndpoint("GET", "/api/salary/other-income/types")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadOtherIncomeTypes : Service<None, IReadOnlyList<OtherIncomeType>>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override ValueTask<Result<IReadOnlyList<OtherIncomeType>>> Run(Call<None> c) =>
        ValueTask.FromResult<Result<IReadOnlyList<OtherIncomeType>>>(OtherIncomeInput.Suggested.Select(t => new OtherIncomeType(t, "salary.income_type." + t)).ToList());
}

/// <summary>The person's other regular income, newest start first. It never enters the salary calculation. The statement names the owner (DATA-03).</summary>
[ServiceEndpoint("GET", "/api/salary/other-income")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class ReadOtherIncome : Service<None, IReadOnlyList<OtherIncomeRow>>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<IReadOnlyList<OtherIncomeRow>>> Run(Call<None> c) =>
        await c.Sql.QueryAsync(SalaryRows.OtherIncomeSql, SalaryRows.ReadOtherIncome, c.Ct, c.UserId);
}

/// <summary>Adds one other income. The history line <c>other_income.added</c> holds the kind and the id, never the amount.</summary>
[ServiceEndpoint("POST", "/api/salary/other-income")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class AddOtherIncome(AuditStore audit) : Service<NewOtherIncome, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(NewOtherIncome input) => input.Clean().Check.Error;

    protected override async ValueTask<Result<Guid>> Run(Call<NewOtherIncome> c)
    {
        var (type, label, amount, note, _) = c.In.Clean();
        var id = Ids.New();
        await c.Tx.ExecAsync("""
            insert into other_income (id, user_id, income_type, label, monthly_amount, valid_from, valid_to, counts_toward_personal_income, note)
            values ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            """, c.Ct, id, c.UserId, type, label, amount, c.In.ValidFrom, c.In.ValidTo, c.In.CountsTowardPersonalIncome, note);
        await audit.AddAsync(c.Tx, c.Caller.Name, "other_income.added", c.Client.Address, $"incomeType={OtherIncomeInput.AuditKind(type)} id={id:D}", c.Ct);
        return id;
    }
}

/// <summary>Changes one other income of the person; the id of somebody else's is "not found" and changes nothing.</summary>
[ServiceEndpoint("PUT", "/api/salary/other-income/{id}")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class UpdateOtherIncome(AuditStore audit, TimeProvider time) : Service<OtherIncomeChange, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(OtherIncomeChange input) => input.Clean().Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<OtherIncomeChange> c)
    {
        var (type, label, amount, note, _) = c.In.Clean();
        var changed = await c.Tx.ExecAsync("""
            update other_income set income_type = $3, label = $4, monthly_amount = $5, valid_from = $6, valid_to = $7, counts_toward_personal_income = $8, note = $9, updated_at = $10
            where id = $1 and user_id = $2
            """, c.Ct, c.In.Id, c.UserId, type, label, amount, c.In.ValidFrom, c.In.ValidTo, c.In.CountsTowardPersonalIncome, note, time.GetUtcNow());
        if (changed != 1) return Error.NotFound();
        await audit.AddAsync(c.Tx, c.Caller.Name, "other_income.updated", c.Client.Address, $"incomeType={OtherIncomeInput.AuditKind(type)} id={c.In.Id:D}", c.Ct);
        return new None();
    }
}

/// <summary>Deletes one other income of the person. Dangerous, so it is never freed.</summary>
[ServiceEndpoint("DELETE", "/api/salary/other-income/{id}")]
[NoTool("milestone 1 has no AI tools for the salary data")]
public sealed class DeleteOtherIncome(AuditStore audit) : Service<OtherIncomeRef, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<OtherIncomeRef> c)
    {
        if (await c.Tx.ExecAsync("delete from other_income where id = $1 and user_id = $2", c.Ct, c.In.Id, c.UserId) != 1) return Error.NotFound();
        await audit.AddAsync(c.Tx, c.Caller.Name, "other_income.deleted", c.Client.Address, $"id={c.In.Id:D}", c.Ct);
        return new None();
    }
}
