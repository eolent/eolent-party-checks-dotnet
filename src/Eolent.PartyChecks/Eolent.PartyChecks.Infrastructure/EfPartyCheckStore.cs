using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Data;
using Eolent.PartyChecks.Application;
using Eolent.PartyChecks.Domain;
using Microsoft.EntityFrameworkCore;

namespace Eolent.PartyChecks.Infrastructure;

/// <summary>The checks in the application's context: the tenant filter of the data layer decides what exists.</summary>
public sealed class EfPartyCheckStore(EolentDbContext context) : IPartyCheckStore
{
    private IQueryable<PartyCheck> Rows => context.Set<PartyCheck>().AsNoTracking();

    /// <inheritdoc />
    public void Add(PartyCheck check) => context.Set<PartyCheck>().Add(check);

    /// <inheritdoc />
    public Task<PartyCheck?> NewestAsync(Guid companyId, string provider, CancellationToken cancellationToken)
        => Rows.Where(c => c.CompanyId == companyId && c.Provider == provider).OrderByDescending(static c => c.CheckedAt).ThenByDescending(static c => c.Id).FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public Task<PartyCheck?> NewestAnsweredAsync(Guid companyId, string provider, string number, CancellationToken cancellationToken)
        => Rows.Where(c => c.CompanyId == companyId && c.Provider == provider && c.Number == number && c.Result != CheckResults.Unavailable)
            .OrderByDescending(static c => c.CheckedAt).ThenByDescending(static c => c.Id).FirstOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PartyCheck>> OfCompanyAsync(Guid companyId, CancellationToken cancellationToken)
        => await context.Set<PartyCheck>().Where(c => c.CompanyId == companyId).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PartyCheck>> ListAsync(CheckFilter filter, CheckPosition? after, int limit, CancellationToken cancellationToken)
    {
        var query = Filtered(filter);
        if (after is not null)
        {
            var (checkedAt, id) = (after.CheckedAt, after.Id);
            query = query.Where(c => c.CheckedAt < checkedAt || (c.CheckedAt == checkedAt && c.Id.CompareTo(id) < 0));
        }

        return await query.OrderByDescending(static c => c.CheckedAt).ThenByDescending(static c => c.Id).Take(limit + 1).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<int> CountAsync(CheckFilter filter, CancellationToken cancellationToken) => Filtered(filter).CountAsync(cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CheckSubject>> UnavailableAsync(CancellationToken cancellationToken)
        => SubjectsAsync(Newest().Where(static c => c.Result == CheckResults.Unavailable), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<CheckSubject>> AnsweredBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken)
        => SubjectsAsync(Newest().Where(c => c.Result != CheckResults.Unavailable && c.CheckedAt < before), cancellationToken);

    private IQueryable<PartyCheck> Filtered(CheckFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = Rows;
        if (filter.Results.Count > 0)
        {
            var results = filter.Results.ToList();
            query = query.Where(c => results.Contains(c.Result));
        }

        if (filter.CompanyIds.Count > 0)
        {
            var companies = filter.CompanyIds.ToList();
            query = query.Where(c => companies.Contains(c.CompanyId));
        }

        if (filter.Providers.Count > 0)
        {
            var providers = filter.Providers.ToList();
            query = query.Where(c => providers.Contains(c.Provider));
        }

        return query;
    }

    // The newest row of each company and register, never an older one that happens to have the wanted result (ERD section 3).
    private IQueryable<PartyCheck> Newest()
    {
        var rows = Rows;
        return rows.Where(c => !rows.Any(n => n.CompanyId == c.CompanyId && n.Provider == c.Provider && n.CheckedAt > c.CheckedAt));
    }

    private static async Task<IReadOnlyList<CheckSubject>> SubjectsAsync(IQueryable<PartyCheck> query, CancellationToken cancellationToken)
    {
        var found = await query.OrderBy(static c => c.CheckedAt).Select(static c => new { c.CompanyId, c.Provider }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. found.Select(static f => new CheckSubject(f.CompanyId, f.Provider)).Distinct()];
    }
}
