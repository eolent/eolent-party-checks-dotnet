# Eolent.PartyChecks

The **Party checks** add-on module of [Eolent](https://github.com/eolent/eolent): it asks the official registers (the EU's VIES for VAT numbers, the Czech ARES for registration numbers) about the numbers a company carries, keeps what they answered, and says when something that was valid no longer is. It never stands in the way of working with a company. It is an extension module of the [Parties](https://github.com/eolent/eolent-parties-dotnet) add-on.

Under construction and not released. The specification is in the hub: the PRD [`docs/prd/party-checks.md`](https://github.com/eolent/eolent/blob/main/docs/prd/party-checks.md) and the ERD [`docs/erd/party-checks.md`](https://github.com/eolent/eolent/blob/main/docs/erd/party-checks.md). The screens are in [eolent-party-checks-react](https://github.com/eolent/eolent-party-checks-react).

## Work on it

```bash
dotnet build                                          # warnings are errors
dotnet test --filter "Category!=Database"             # the module's tests and the architecture rules
```

See [`AGENTS.md`](AGENTS.md). Licence: Apache-2.0.
