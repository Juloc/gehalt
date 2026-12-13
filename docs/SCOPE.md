# Scope: what we build now

One page, to keep us on track. **This file says what we build right now and wins whenever a wish and this page disagree.** A new idea goes into `docs/IDEAS.md`, not into code. The owner decided the content on 2026-12-11 in one form (three parts); his answers are summed up at the end of this page.

Status: **scope agreed, nothing built.** Next: complete the inventory of FullWorth's salary and pension part ([INVENTORY.md](INVENTORY.md)), then the design (`docs/ARCHITECTURE.md`), then the milestones in detail. The app is created with base's `scripts/new-app.sh` after this page.

## What this app is

**Gehalt** is the salary and pension app of the family: gross-to-net, salary history, payslips and employment contracts, the occupational pension and its forecast. It replaces the salary (Compensation) and pension part of FullWorth. Money on the accounts belongs to Finanzen, receipts to Belege.

## Goal

1. Every number is right and can be traced: to the tax year's rules, a payslip, a contract or a pension statement.
2. Each person has their own data. A person can let another person of the household read theirs.
3. It looks and works like the other apps of the family (base, sign-in through JulOS), on the phone and on the desktop.
4. It runs alone. Finanzen and JulOS only add comfort through capabilities.

## The way

- **A new app next to the old one**, built on the base and developed only against **made-up test data**.
- **Nothing is taken over from FullWorth** (owner, 2026-12-11). Gehalt starts empty; the owner enters or uploads his data again. There is no export from FullWorth and no import of its data.
- **FullWorth keeps running** for salary and pension until this app can do everything in "Version 1.0" below. It is switched off only with the owner's yes, once Finanzen, Belege and Gehalt all run (owner, 2026-12-11).

## Who

- Every adult of the family has **their own** salary and pension data. Without a release, nobody sees anything of another person.
- A person can **release their data to another person of the household (partner), read only**. With a release, a **household view** shows both together (for example both net pays). Nothing can be changed through a release.
- This needs the sharing change in the base that Finanzen asks for (Finanzen ARCHITECTURE 7, DATA-03 and SEC-03); Gehalt uses the base's part and does not build its own.

## Version 1.0

**1.0 holds milestones 1, 2, 3 and 6; milestones 4 (benchmarks) and 5 (sharing, capabilities to Finanzen) come in 1.1** (owner, 2026-12-13). Milestones 1 to 3 may run in parallel, each slice on its own branch (owner, 2026-12-13). Each one ends in something that runs against the test data and can be shown. Order as agreed; details follow after the architecture.

| # | Milestone | Done when |
|---|---|---|
| 1 | **Gross-to-net and salary history** | FullWorth's gross-to-net engine taken over as is, with its tax reference tests. A person's profile; the salary history (dated changes, profile in force per date, salary levels per year, annual gross in parts); the real change against consumer prices (public price series, licence checked). Gross and net per month come out of it. |
| 2 | **Payslips and contracts, read in** | Upload of PDF or photo, text recognition (the base's module; until it exists an uploaded document is typed in at review, no package of our own: owner, 2026-12-13), AI through JulOS's AI access (no AI bridge of its own), review before saving, the monthly record, the net change explained. Employment contracts with their states and change log; the payslip's gross checked against the contract. **Paperless**: payslips and contracts are found there too and reviewed before saving. Everything also works without AI and without Paperless. |
| 3 | **Occupational pension** | Contracts, contributions, funds and costs; pension statements uploaded, read, reviewed, kept as snapshots, duplicates refused; the projection with its variants (never written back as a value). |
| 4 | **Salary benchmarks** | Median, P25 and P75 by job, state and experience. **Only after the data's licence is checked**; if it does not allow our use, this milestone goes back to the owner. |
| 5 | **Sharing and capabilities** | Read-only release to a household member and the household view. The capabilities below are offered and used. |
| 6 | **The switch** | The owner has entered his data and checked it against FullWorth. Then his yes; FullWorth is switched off only together with the other two apps. |

Whether each milestone's pages are first designed with the owner (as in Finanzen: three clickable drafts per page) is asked before milestone 1.

## Not in 1.0

- Named scenarios and their comparison, the optimizer and negotiation help (owner, 2026-12-11: not chosen). They go to IDEAS.
- Entering payslips by hand as the only way: reading them in comes in milestone 2 (owner chose "read in at once"). Correcting a read value by hand is part of the review.
- **Housing costs** (heating, water, electricity). They are not salary and leave Gehalt. The owner sees them with the meter app (ha-zaehler); how they connect there needs its own concept with him.
- An own document app instead of Paperless: a later idea of the owner.

## Capabilities (comfort, never a condition)

The boundary with Finanzen is fixed in Finanzen's `docs/SCOPE.md` (Capabilities). Names and fields are fixed as files in `base/docs/capabilities/`.

| Gehalt offers | Used by | Without Gehalt |
|---|---|---|
| The expected salary (when, how much net) | Finanzen: forecast and budgets | an estimate from the last payments |
| Gross and net per month | Finanzen: savings rate | the incoming payments only |
| **The value of each occupational pension contract and its history** (new, owner 2026-12-11: "as a link in 1.0") | Finanzen: net worth | the value entered by hand |

| Gehalt uses, when present | From | Without the other app |
|---|---|---|
| Search bookings (find the salary payment) | Finanzen | the payslip alone |
| Fixed costs and contracts | Finanzen | net pay without "what is left" |
| Spending per category per month | Finanzen | prices from the public series only |
| Balances and net worth | Finanzen | the pension forecast without them |

**Open with Finanzen:** the third offer (pension value) is not yet in Finanzen's scope. It must be agreed with the Finanzen chief before milestone 5, including whether the employee share of the pension is also offered as a fixed cost (FullWorth wrote one).

## The owner's answers (2026-12-11)

1. Who: each person their own data; the household (partner) can share, read only after a release, with a household view.
2. First milestone: gross-to-net and salary history.
3. Payslips and contracts: read in from the start (text recognition, AI through JulOS).
4. FullWorth's data: nothing taken over, start empty.
5. Pension: in 1.0, as its own milestone after the salary part.
6. Pension value for Finanzen: as a link (capability) in 1.0.
7. Paperless: own upload, and Paperless already in 1.0; an own document app is a later idea.
8. Housing costs: belong to the meter app (ha-zaehler); a concept for the connection is still needed.
9. Extras: the real change against prices and the salary benchmarks; not scenarios, optimizer or negotiation.
10. When: now, in parallel with Belege (decided 2026-12-11 before this form).
