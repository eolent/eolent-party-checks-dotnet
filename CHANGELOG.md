# Changelog

Every released version of the `Eolent.PartyChecks*` packages, newest first. While the version is `0.x` a breaking change is allowed but must be recorded here (hub ADR 0004).

## Unreleased

## 0.2.0-alpha.17

**Upgrade from `0.2.0-alpha.15`:** this version needs the kernel `0.2.0-alpha.17` or later in the `0.2` minor, and `Eolent.Parties` `0.2.0-alpha.17`. Raise `Eolent.PartyChecks` to `0.2.0-alpha.17` in `Directory.Packages.props`, together with the kernel and Parties, then restore. Nothing in the module changed: the version was raised with the others (one version for all of Eolent, hub ADR 0024). There is no schema change, and no endpoint or setting changed. (No `0.2.0-alpha.16` of this module was published.)

### Changed

- **Built on the kernel `0.2.0-alpha.17`** (`EolentKernelVersion`) and on Parties `0.2.0-alpha.17` (`EolentPartiesVersion`); the module's dependency on `parties` is now `>=0.2.0-alpha.17 <0.3.0`. The kernel's alpha.17 moved its people lookup to `GET /api/v1/user-lookup`; this module does not use it.

## 0.2.0-alpha.15

**First release:** the module has not been published before, so there is nothing to upgrade from. Add `Eolent.PartyChecks` `0.2.0-alpha.15` to `Directory.Packages.props` of an application on the kernel `0.2.0-alpha.15` (`0.2` minor) with `Eolent.Parties` `0.2.0-alpha.15`, then follow the README.

### Added

- **The module `party-checks`** (hub PRD `docs/prd/party-checks.md`): checks of the VAT and registration numbers of the companies of Parties with VIES and ARES, queued by the Parties events, on demand and by the `PartyChecks.Retry` and `PartyChecks.Recheck` jobs; the event `party-checks.check.invalidated`; erasure of an erased company's checks. No register is called until a tenant names one in `PartyChecks.Providers`.
- The OpenAPI description of the module, `openapi/party-checks.v1.json`.
