using Base.Core;
using Base.Service;
using Gehalt.Documents;
using Gehalt.Engine;
using Gehalt.Payslips;

namespace Gehalt.Contracts;

/// <summary>
/// The contract part in one answer: the person's states, the change log (newest first, computed, no text) and the hints from the check against the payslips (computed). Nothing of it is stored.
/// </summary>
[ServiceEndpoint("GET", "/api/contracts")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class ReadContracts : Service<None, ContractsView>
{
    public override ServiceInfo Info => new(Op.Read, "salary.read");

    protected override async ValueTask<Result<ContractsView>> Run(Call<None> c)
    {
        var batch = c.Sql.Batch();
        var states = batch.Add(ContractRows.AllSql, ContractRows.Read, c.UserId);
        var slips = batch.Add(PayslipRows.AllSql, PayslipRows.Read, c.UserId);
        await batch.RunAsync(c.Ct);
        var views = states.Items.Select(ContractRows.View).ToList();
        return new ContractsView(states.Items, ContractChangeLog.Build(views), ContractReconciliation.Reconcile(views, slips.Items.Select(PayslipRows.Figures).ToList()));
    }
}

/// <summary>Adds a state of the contract. Two states of one kind do not hold from the same day: <c>contract_state.exists</c> with the existing id in <c>fields.existing</c>. The audit row <c>contract_state.added</c> names the row, never an amount.</summary>
[ServiceEndpoint("POST", "/api/contracts")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class AddContractState(ContractWriter writer) : Service<ContractStateInput, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(ContractStateInput input) => input.Normalize().Check.Error;

    protected override async ValueTask<Result<Guid>> Run(Call<ContractStateInput> c) => await writer.SaveAsync(c.Tx, c.UserId, c.In.Normalize().Clean, replace: false, null, c.Ct);
}

/// <summary>Changes one state of the person; the id of somebody else's is "not found" and changes nothing.</summary>
[ServiceEndpoint("PUT", "/api/contracts/{id}")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class UpdateContractState(ContractWriter writer) : Service<ContractStateChange, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write");

    protected override Error? Validate(ContractStateChange input) => input.AsInput().Normalize().Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<ContractStateChange> c) => await writer.UpdateAsync(c.Tx, c.UserId, c.In.Id, c.In.AsInput().Normalize().Clean, c.Ct);
}

/// <summary>Deletes one state of the person. Dangerous, so it is never freed.</summary>
[ServiceEndpoint("DELETE", "/api/contracts/{id}")]
[NoTool("milestone 2 has no AI tools for the salary data")]
public sealed class DeleteContractState(ContractWriter writer) : Service<ContractStateRef, None>
{
    public override ServiceInfo Info => new(Op.Write, "salary.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<ContractStateRef> c) => await writer.DeleteAsync(c.Tx, c.UserId, c.In.Id, c.Ct);
}
