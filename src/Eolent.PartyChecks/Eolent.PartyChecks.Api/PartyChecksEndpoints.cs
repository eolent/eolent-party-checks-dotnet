using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Manifests;
using Eolent.Parties.Contracts;
using Eolent.PartyChecks.Application;
using Eolent.PartyChecks.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Eolent.PartyChecks.Api;

/// <summary>A check as the API shows it (PRD R1). <c>companyName</c> is read from Parties and is null when Parties has no such company.</summary>
public sealed record PartyCheckResponse(
    Guid Id,
    Guid CompanyId,
    string? CompanyName,
    string Provider,
    string? Number,
    DateTimeOffset CheckedAt,
    string Result,
    string? RegisterName,
    string? RegisterAddress,
    string? Error,
    DateTimeOffset CreatedAt);

/// <summary>The list of checks (spec/api-conventions.md section 5).</summary>
public sealed record PartyCheckListResponse(IReadOnlyList<PartyCheckResponse> Items, string? NextCursor, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalCount = null);

/// <summary>The checks of one company (R2): the newest per register, and the registers <em>Check now</em> would ask.</summary>
public sealed record CompanyChecksResponse(IReadOnlyList<PartyCheckResponse> Items, IReadOnlyList<string> Providers);

/// <summary>The operations of the module. The manifest's <c>operations</c> are generated from these declarations (run the tests with <c>EOLENT_UPDATE_MANIFESTS=1</c>).</summary>
public static class PartyChecksEndpoints
{
    /// <summary>The module's manifest name.</summary>
    public const string Module = "party-checks";

    private const string CursorPurpose = "party-checks";

    private static readonly ListQuerySpec Spec = new()
    {
        Filterable = [new ListFilterSpec("result"), new ListFilterSpec("provider"), new ListFilterSpec("companyId", ListFilterType.Uuid)],
        Sortable = ["checkedAt"],
        DefaultSort = new ListSort("checkedAt", Descending: true),
    };

    /// <summary>Maps the operations of the module.</summary>
    public static IEndpointRouteBuilder MapEolentPartyChecks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/party-checks", (Func<HttpContext, IPartyCheckStore, ICompanyLookup, ListCursorCodec, Task<IResult>>)ListAsync)
            .RequirePermission("PartyChecks.Checks.Read")
            .EolentOperation(Module, "partyChecksList", Tenancy.TenantScoped, "PartyCheck", "The checks of the current tenant, newest first; filter[result], filter[provider] and filter[companyId].")
            .EolentList(Spec)
            .Produces<PartyCheckListResponse>(StatusCodes.Status200OK);
        endpoints.MapGet("/api/v1/companies/{companyId}/party-checks", (Func<string, HttpContext, PartyCheckService, ICompanyLookup, Task<IResult>>)OfCompanyAsync)
            .RequirePermission("PartyChecks.Checks.Read")
            .EolentOperation(Module, "partyChecksCompaniesGet", Tenancy.TenantScoped, "PartyCheck", "The newest check of a company per register, and the registers that a check started now would ask.")
            .Produces<CompanyChecksResponse>(StatusCodes.Status200OK);
        endpoints.MapPost("/api/v1/companies/{companyId}/party-checks", (Func<string, HttpContext, PartyCheckService, ICompanyLookup, Task<IResult>>)CheckNowAsync)
            .RequirePermission("PartyChecks.Checks.Run")
            .EolentOperation(Module, "partyChecksCompaniesCheck", Tenancy.TenantScoped, "PartyCheck", "Check a company now with every register that applies and is switched on. A deactivated or erased company is refused.")
            .Idempotent()
            .Produces<CompanyChecksResponse>(StatusCodes.Status200OK);
        return endpoints;
    }

    private static async Task<IResult> OfCompanyAsync(string companyId, HttpContext context, PartyCheckService service, ICompanyLookup companies)
    {
        var checks = await service.OfCompanyAsync(ParseId(companyId), context.RequestAborted).ConfigureAwait(false);
        return Results.Ok(new CompanyChecksResponse(await ShowAsync(checks.Latest, companies, context).ConfigureAwait(false), checks.Providers));
    }

    private static async Task<IResult> CheckNowAsync(string companyId, HttpContext context, PartyCheckService service, ICompanyLookup companies)
    {
        var checks = await service.CheckNowAsync(ParseId(companyId), context.RequestAborted).ConfigureAwait(false);
        return Results.Ok(new CompanyChecksResponse(await ShowAsync(checks.Latest, companies, context).ConfigureAwait(false), checks.Providers));
    }

    private static async Task<IResult> ListAsync(HttpContext context, IPartyCheckStore store, ICompanyLookup companies, ListCursorCodec codec)
    {
        var request = ListQueryParser.Parse(context.Request, Spec);
        if (request.Sort.Count > 1 || !request.Sort[0].Descending)
        {
            throw new EolentValidationException([ValidationItem.InvalidParameter("sort")]);
        }

        var filter = new CheckFilter(
            Values(request, "result", [CheckResults.Valid, CheckResults.Invalid, CheckResults.Unavailable]),
            request.Equal.TryGetValue("companyId", out var ids) ? [.. ids.Cast<Guid>()] : [],
            Values(request, "provider", [CheckProviders.Vies, CheckProviders.Ares]));

        CheckPosition? after = null;
        if (request.Cursor is not null)
        {
            var position = codec.Decode(CursorPurpose, request, request.Cursor);
            if (position is null || position.Count != 2 || !Guid.TryParse(position[1], out var id)
                || !DateTimeOffset.TryParse(position[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var checkedAt))
            {
                throw new EolentValidationException([ValidationItem.InvalidParameter("cursor")]);
            }

            after = new CheckPosition(checkedAt, id);
        }

        int? total = request.IncludeTotal ? await store.CountAsync(filter, context.RequestAborted).ConfigureAwait(false) : null;
        var found = await store.ListAsync(filter, after, request.Limit, context.RequestAborted).ConfigureAwait(false);
        var page = found.Take(request.Limit).ToList();
        var next = found.Count > page.Count
            ? codec.Encode(CursorPurpose, request, [page[^1].CheckedAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture), page[^1].Id.ToString()])
            : null;
        return Results.Json(new PartyCheckListResponse(await ShowAsync(page, companies, context).ConfigureAwait(false), next, total));
    }

    private static List<string> Values(ListRequest request, string property, string[] allowed)
    {
        var values = request.Equal.TryGetValue(property, out var found) ? found.Select(static v => Convert.ToString(v, CultureInfo.InvariantCulture)!).ToList() : [];
        return values.TrueForAll(v => allowed.Contains(v)) ? values : throw new EolentValidationException([ValidationItem.InvalidParameter($"filter[{property}]")]);
    }

    // The names come from Parties through its lookup, at most a page of ids at once (ADR 0009: no join across modules).
    private static async Task<IReadOnlyList<PartyCheckResponse>> ShowAsync(IReadOnlyList<PartyCheck> checks, ICompanyLookup companies, HttpContext context)
    {
        var names = (await companies.GetManyAsync([.. checks.Select(static c => c.CompanyId).Distinct()], context.RequestAborted).ConfigureAwait(false)).ToDictionary(static c => c.Id, static c => c.Name);
        return [.. checks.Select(c => new PartyCheckResponse(
            c.Id, c.CompanyId, names.GetValueOrDefault(c.CompanyId), c.Provider, c.Number, c.CheckedAt, c.Result, c.RegisterName, c.RegisterAddress, c.Error, c.CreatedAt))];
    }

    // An id that is not a UUID names nothing, like an id of another tenant: the same 404.
    private static Guid ParseId(string text) => Guid.TryParse(text, out var id) ? id : throw EolentException.NotFound();
}
