using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Eolent.PartyChecks.Domain;

namespace Eolent.PartyChecks.Application;

/// <summary>The place in the list after which a page starts: newest first, the id breaking ties.</summary>
/// <param name="CheckedAt">The time of the last item of the page before.</param>
/// <param name="Id">Its id.</param>
public sealed record CheckPosition(DateTimeOffset CheckedAt, Guid Id);

/// <summary>What the list is filtered by (PRD R3); an empty list is no filter.</summary>
public sealed record CheckFilter(IReadOnlyList<string> Results, IReadOnlyList<Guid> CompanyIds, IReadOnlyList<string> Providers);

/// <summary>A company and a register.</summary>
public sealed record CheckSubject(Guid CompanyId, string Provider);

/// <summary>The checks of the current tenant.</summary>
public interface IPartyCheckStore
{
    /// <summary>Adds a row to the unit of work.</summary>
    void Add(PartyCheck check);

    /// <summary>The newest check of a company with a register, or null.</summary>
    Task<PartyCheck?> NewestAsync(Guid companyId, string provider, CancellationToken cancellationToken);

    /// <summary>The newest check that is not <c>unavailable</c> of this company, register and number, or null (R4).</summary>
    Task<PartyCheck?> NewestAnsweredAsync(Guid companyId, string provider, string number, CancellationToken cancellationToken);

    /// <summary>All checks of a company, tracked: for the erasure, and to pick the newest of each register.</summary>
    Task<IReadOnlyList<PartyCheck>> OfCompanyAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>A page of the list, newest first, with one item more than <paramref name="limit"/> when there is a next page.</summary>
    Task<IReadOnlyList<PartyCheck>> ListAsync(CheckFilter filter, CheckPosition? after, int limit, CancellationToken cancellationToken);

    /// <summary>How many checks the filter selects.</summary>
    Task<int> CountAsync(CheckFilter filter, CancellationToken cancellationToken);

    /// <summary>The companies and registers whose newest check is <c>unavailable</c>, the longest waiting first (W4).</summary>
    Task<IReadOnlyList<CheckSubject>> UnavailableAsync(CancellationToken cancellationToken);

    /// <summary>The companies and registers whose newest check is <c>valid</c> or <c>invalid</c> and older than <paramref name="before"/>, the oldest first (W5).</summary>
    Task<IReadOnlyList<CheckSubject>> AnsweredBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken);
}
