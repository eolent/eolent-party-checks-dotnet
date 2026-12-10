# Changelog

Every released version of the `Eolent.PartyChecks*` packages, newest first. While the version is `0.x` a breaking change is allowed but must be recorded here (hub ADR 0004).

## Unreleased

### Added

- **The module `party-checks`** (hub PRD `docs/prd/party-checks.md`): checks of the VAT and registration numbers of the companies of Parties with VIES and ARES, queued by the Parties events, on demand and by the `PartyChecks.Retry` and `PartyChecks.Recheck` jobs; the event `party-checks.check.invalidated`; erasure of an erased company's checks. No register is called until a tenant names one in `PartyChecks.Providers`.
- The OpenAPI description of the module, `openapi/party-checks.v1.json`.
