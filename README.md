# Eolent.PartyChecks

The **Party checks** add-on module of [Eolent](https://github.com/eolent/eolent): it asks the official registers (the EU's VIES for VAT numbers, the Czech ARES for registration numbers) about the numbers a company carries, keeps what they answered, and says when something that was valid no longer is. It never stands in the way of working with a company. It is an extension module of the [Parties](https://github.com/eolent/eolent-parties-dotnet) add-on.

> **Status: alpha.** First released as `0.2.0-alpha.15`, with the kernel's version (one version for all of Eolent, hub ADR 0024). While the version is `0.x` a breaking change is allowed but is recorded in the [CHANGELOG](CHANGELOG.md).

## Install

In an application made with `dotnet new eolent-saas` (or `eolent new`), with the kernel and Parties at the same version:

```xml
<!-- Directory.Packages.props -->
<PackageVersion Include="Eolent.Parties" Version="0.2.0-alpha.19" />
<PackageVersion Include="Eolent.PartyChecks" Version="0.2.0-alpha.19" />

<!-- the host project -->
<PackageReference Include="Eolent.Parties" />
<PackageReference Include="Eolent.PartyChecks" />
```

| Version of `Eolent.PartyChecks` | Kernel (`Eolent.Kernel*`) | Parties (`Eolent.Parties*`) |
|---|---|---|
| `0.2.0-alpha.19` | `>=0.2.0-alpha.19 <0.3.0` | `>=0.2.0-alpha.19 <0.3.0` |
| `0.2.0-alpha.18` | `>=0.2.0-alpha.18 <0.3.0` | `>=0.2.0-alpha.18 <0.3.0` |
| `0.2.0-alpha.17` | `>=0.2.0-alpha.17 <0.3.0` | `>=0.2.0-alpha.17 <0.3.0` |
| `0.2.0-alpha.15` | `>=0.2.0-alpha.15 <0.3.0` | `>=0.2.0-alpha.15 <0.3.0` |

**No register is called until a tenant names one** in the setting `PartyChecks.Providers` (`vies,ares`). It is empty by default because the usage terms of VIES and ARES have not been read yet: read them before you switch a register on.

## Use it in an application

Next to the Parties module, in a host with the data layer, `AddEolentOutbox()`, `AddEolentSettings()` and `AddEolentListQueries()`:

```csharp
modules.AddModule(new PartiesModule());
modules.AddModule(new PartyChecksModule());   // inside AddEolent
app.MapEolentParties();
app.MapEolentPartyChecks();
```

Give the application's context the module's model (`new PartyChecksModel()`) and add a migration (`eolent migrations add AddPartyChecks`). The two jobs run where the host runs the scheduler (`AddEolentJobs()` and the jobs module). The permissions, settings, events and operations are in the manifest, [`module.json`](src/Eolent.PartyChecks/Eolent.PartyChecks.Api/module.json).

| Operation | Permission |
|---|---|
| `GET /api/v1/party-checks`: the checks, with `filter[result]`, `filter[provider]`, `filter[companyId]` | `PartyChecks.Checks.Read` |
| `GET /api/v1/companies/{companyId}/party-checks`: the newest result per register | `PartyChecks.Checks.Read` |
| `POST /api/v1/companies/{companyId}/party-checks`: _Check now_ | `PartyChecks.Checks.Run` |

A check is made while the outbox delivers the Parties event, after the company is saved: a register that is slow or down never holds up or fails a change of a company. What could not be answered is stored as `unavailable` and asked again hourly.

## The specification is in the hub: the PRD [`docs/prd/party-checks.md`](https://github.com/eolent/eolent/blob/main/docs/prd/party-checks.md) and the ERD [`docs/erd/party-checks.md`](https://github.com/eolent/eolent/blob/main/docs/erd/party-checks.md). The screens are in [eolent-party-checks-react](https://github.com/eolent/eolent-party-checks-react).

## Work on it

```bash
dotnet build                                          # warnings are errors
dotnet test --filter "Category!=Database"             # the module's tests and the architecture rules
dotnet test --filter "Database=postgresql"            # the data contract on a real PostgreSQL (Docker)
dotnet test --filter "Database=sqlserver"             # and on SQL Server (Docker; accepts Microsoft's image licence)
```

See [`AGENTS.md`](AGENTS.md). Licence: Apache-2.0.
