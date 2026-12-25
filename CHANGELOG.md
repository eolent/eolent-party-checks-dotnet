# Changelog

Every released version of the `Eolent.PartyChecks*` packages, newest first. While the version is `0.x` a breaking change is allowed but must be recorded here (hub ADR 0004).

## Unreleased

## 0.2.0-alpha.15

**First release:** the module has not been published before, so there is nothing to upgrade from. Add `Eolent.PartyChecks` `0.2.0-alpha.15` to `Directory.Packages.props` of an application on the kernel `0.2.0-alpha.15` (`0.2` minor) with `Eolent.Parties` `0.2.0-alpha.15`, then follow the README.

### Added

- **The module `party-checks`** (hub PRD `docs/prd/party-checks.md`): checks of the VAT and registration numbers of the companies of Parties with VIES and ARES, queued by the Parties events, on demand and by the `PartyChecks.Retry` and `PartyChecks.Recheck` jobs; the event `party-checks.check.invalidated`; erasure of an erased company's checks. No register is called until a tenant names one in `PartyChecks.Providers`.
- The OpenAPI description of the module, `openapi/party-checks.v1.json`.
