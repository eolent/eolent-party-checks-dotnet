# AGENTS.md: the Party checks module

The specification is the hub's `docs/prd/party-checks.md` and `docs/erd/party-checks.md`; they come first. Layout: `Contracts` (the event), `Domain`, `Application` (use cases, event subscribers, jobs), `Infrastructure` (tables, the calls to the registers), `Api` (manifest, registration, operations), and the package `Eolent.PartyChecks`.

## Rules that are easy to break

- Only `Eolent.Parties.Contracts` of Parties is used; the events are named by their text. `parties.company.erased` names the record `id`, the other company events `companyId`.
- A company is read with `ICompanyLookup.GetManyAsync` (untracked), immediately before a call and again in the transaction that saves the answer (R5).
- The row and the event of R4 are saved in one serialisable transaction.
- A register client never throws for what a register or the network does: that is a result (N1, N3).
- The entity is not audited: an audit copy of the number, name and address would outlive the erasure.
- After changing an endpoint run the tests with `EOLENT_UPDATE_MANIFESTS=1`, build, run them again, then with `EOLENT_UPDATE_OPENAPI=1`.
