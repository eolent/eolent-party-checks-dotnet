using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Outbox;
using Eolent.Kernel.Persistence;
using Eolent.Kernel.Settings;
using Eolent.Parties.Contracts;
using Eolent.PartyChecks.Contracts;
using Eolent.PartyChecks.Domain;

namespace Eolent.PartyChecks.Application;

/// <summary>A register that applies to a company and the number it would be asked about.</summary>
public sealed record ApplicableCheck(string Provider, string Number);

/// <summary>What the company screen shows (PRD R2).</summary>
/// <param name="Latest">The newest check of each register that was ever asked.</param>
/// <param name="Providers">The registers <em>Check now</em> would ask; empty when none is switched on or applies, or the company is not active.</param>
public sealed record CompanyChecks(IReadOnlyList<PartyCheck> Latest, IReadOnlyList<string> Providers);

/// <summary>The use cases of the module. Nothing here is thrown back into Parties (PRD N2): the events are handled after the company is saved.</summary>
public sealed class PartyCheckService
{
    private const int NameLength = 500;
    private const int AddressLength = 1000;
    private const int ErrorLength = 200;

    private readonly IPartyCheckStore _store;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly IOutbox _outbox;
    private readonly ISettings _settings;
    private readonly ICompanyLookup _companies;
    private readonly IReadOnlyList<IPartyCheckProvider> _providers;

    /// <summary>Creates the service.</summary>
    public PartyCheckService(IPartyCheckStore store, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, IOutbox outbox, ISettings settings, ICompanyLookup companies, IEnumerable<IPartyCheckProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _store = store;
        _unit = unit;
        _ids = ids;
        _time = time;
        _outbox = outbox;
        _settings = settings;
        _companies = companies;
        _providers = [.. providers];
    }

    /// <summary>
    /// Checks what changed on a company (W1): each register that applies, is switched on and whose newest check of this company has another number. An event that changed neither number does nothing.
    /// </summary>
    public async Task CheckChangedAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var company = await ActiveCompanyAsync(companyId, cancellationToken).ConfigureAwait(false);
        if (company is null)
        {
            return;
        }

        foreach (var check in await ApplicableAsync(company, cancellationToken).ConfigureAwait(false))
        {
            var newest = await _store.NewestAsync(companyId, check.Provider, cancellationToken).ConfigureAwait(false);
            if (newest?.Number != check.Number)
            {
                await CheckAsync(companyId, check.Provider, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary><em>Check now</em> (W3): every register that applies and is switched on.</summary>
    /// <exception cref="EolentValidationException">The company is deactivated or erased (R5).</exception>
    public async Task<CompanyChecks> CheckNowAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var company = await RequiredAsync(companyId, cancellationToken).ConfigureAwait(false);
        if (!IsActive(company))
        {
            throw new EolentValidationException([new ValidationItem("PartyChecks.Check.CompanyNotActive")]);
        }

        foreach (var check in await ApplicableAsync(company, cancellationToken).ConfigureAwait(false))
        {
            await CheckAsync(companyId, check.Provider, cancellationToken).ConfigureAwait(false);
        }

        return await OfCompanyAsync(companyId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The newest checks of a company, and what <em>Check now</em> would ask.</summary>
    public async Task<CompanyChecks> OfCompanyAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var company = await RequiredAsync(companyId, cancellationToken).ConfigureAwait(false);
        var rows = await _store.OfCompanyAsync(companyId, cancellationToken).ConfigureAwait(false);
        var latest = rows.GroupBy(static r => r.Provider)
            .Select(static g => g.OrderByDescending(static r => r.CheckedAt).ThenByDescending(static r => r.Id).First())
            .OrderBy(static r => r.Provider, StringComparer.Ordinal)
            .ToList();
        var providers = IsActive(company) ? (await ApplicableAsync(company, cancellationToken).ConfigureAwait(false)).Select(static c => c.Provider).ToList() : [];
        return new CompanyChecks(latest, providers);
    }

    /// <summary>Checks again every company whose last result is <c>unavailable</c> (W4).</summary>
    public async Task RetryAsync(CancellationToken cancellationToken)
    {
        if ((await SwitchedOnAsync(cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return;
        }

        foreach (var subject in await _store.UnavailableAsync(cancellationToken).ConfigureAwait(false))
        {
            await CheckAsync(subject.CompanyId, subject.Provider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Checks again the old results, only when the tenant has switched it on (W5, S2).</summary>
    public async Task RecheckAsync(CancellationToken cancellationToken)
    {
        if (!await _settings.GetAsync<bool>(PartyChecksSettings.RecheckEnabled, cancellationToken: cancellationToken).ConfigureAwait(false)
            || (await SwitchedOnAsync(cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            return;
        }

        // A value below one day would ask about every company every day: it counts as one day.
        var days = Math.Clamp(await _settings.GetAsync<int>(PartyChecksSettings.RecheckDays, cancellationToken: cancellationToken).ConfigureAwait(false), 1, 36500);
        foreach (var subject in await _store.AnsweredBeforeAsync(_time.GetUtcNow().AddDays(-days), cancellationToken).ConfigureAwait(false))
        {
            await CheckAsync(subject.CompanyId, subject.Provider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Removes the numbers, names, addresses and error texts of an erased company's checks (R5).</summary>
    public async Task EraseAsync(Guid companyId, CancellationToken cancellationToken)
    {
        foreach (var row in await _store.OfCompanyAsync(companyId, cancellationToken).ConfigureAwait(false))
        {
            row.Erase();
        }

        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    // The company is read again here, immediately before the call (R5): in a job a long time may have passed since the list was made, and the number may have changed.
    private async Task CheckAsync(Guid companyId, string provider, CancellationToken cancellationToken)
    {
        var company = await ActiveCompanyAsync(companyId, cancellationToken).ConfigureAwait(false);
        if (company is null)
        {
            return;
        }

        var check = (await ApplicableAsync(company, cancellationToken).ConfigureAwait(false)).FirstOrDefault(c => c.Provider == provider);
        var register = _providers.FirstOrDefault(p => p.Name == provider);
        if (check is null || register is null)
        {
            return;
        }

        var answer = await register.CheckAsync(check.Number, cancellationToken).ConfigureAwait(false);

        // The row and its event are one transaction, serialisable so that two checks that run together cannot both see the old "valid" and publish twice (R4).
        await _unit.ExecuteSerializableAsync(
            async token =>
            {
                // The company may have been erased or deactivated while the register was answering: nothing of the answer is kept then.
                if (await ActiveCompanyAsync(companyId, token).ConfigureAwait(false) is null)
                {
                    return false;
                }

                var before = await _store.NewestAnsweredAsync(companyId, provider, check.Number, token).ConfigureAwait(false);
                var now = _time.GetUtcNow();
                var row = new PartyCheck
                {
                    Id = _ids.NewId(),
                    CompanyId = companyId,
                    Provider = provider,
                    Number = check.Number,
                    CheckedAt = now,
                    CreatedAt = now,
                    Result = answer.Result,
                    RegisterName = Cut(answer.Name, NameLength),
                    RegisterAddress = Cut(answer.Address, AddressLength),
                    Error = Cut(answer.Error, ErrorLength),
                };
                _store.Add(row);
                if (row.Result == CheckResults.Invalid && before?.Result == CheckResults.Valid)
                {
                    _outbox.Publish(PartyCheckEvents.Invalidated, new PartyCheckInvalidatedData(row.Id, companyId, provider), row.Id.ToString());
                }

                await _unit.CommitAsync(token).ConfigureAwait(false);
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<ApplicableCheck>> ApplicableAsync(CompanyInfo company, CancellationToken cancellationToken)
    {
        var on = await SwitchedOnAsync(cancellationToken).ConfigureAwait(false);
        var checks = new List<ApplicableCheck>();
        if (on.Contains(CheckProviders.Ares) && RegisterNumbers.Ares(company.RegistrationNumber, company.Country) is { } ico)
        {
            checks.Add(new ApplicableCheck(CheckProviders.Ares, ico));
        }

        if (on.Contains(CheckProviders.Vies) && RegisterNumbers.Vies(company.TaxNumber, company.Country) is { } vat)
        {
            checks.Add(new ApplicableCheck(CheckProviders.Vies, vat));
        }

        return checks;
    }

    // S1: the registers the tenant uses. Empty, set or by default, switches every call off.
    private async Task<IReadOnlySet<string>> SwitchedOnAsync(CancellationToken cancellationToken)
    {
        var value = await _settings.GetAsync<string>(PartyChecksSettings.Providers, cancellationToken: cancellationToken).ConfigureAwait(false);
        return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(static p => p.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
    }

    // GetManyAsync reads without tracking, so a second read in the same unit of work sees what is in the database now, not the first copy.
    private async Task<CompanyInfo?> FindAsync(Guid companyId, CancellationToken cancellationToken)
    {
        var found = await _companies.GetManyAsync([companyId], cancellationToken).ConfigureAwait(false);
        return found.Count > 0 ? found[0] : null;
    }

    private async Task<CompanyInfo> RequiredAsync(Guid companyId, CancellationToken cancellationToken)
        => await FindAsync(companyId, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    private async Task<CompanyInfo?> ActiveCompanyAsync(Guid companyId, CancellationToken cancellationToken)
        => await FindAsync(companyId, cancellationToken).ConfigureAwait(false) is { } company && IsActive(company) ? company : null;

    private static bool IsActive(CompanyInfo company) => !company.IsErased && company.Status == "active";

    private static string? Cut(string? value, int length) => value is null || value.Length <= length ? value : value[..(char.IsHighSurrogate(value[length - 1]) ? length - 1 : length)];
}
