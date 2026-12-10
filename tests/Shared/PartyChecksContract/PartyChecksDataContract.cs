using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Data;
using Eolent.Kernel.Tenants;
using Eolent.PartyChecks.Application;
using Eolent.PartyChecks.Domain;
using Eolent.PartyChecks.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Eolent.PartyChecks.DataContract;

/// <summary>What only a real database shows (ERD section 3): the check constraints, and the store's queries translating (newest per company and register, paging, filters).</summary>
public abstract class PartyChecksDataContract
{
    private static readonly Guid TenantA = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002");

    /// <summary>Configures the provider for the database called <paramref name="database"/>, creating the database and its schema when the provider needs it.</summary>
    protected abstract void UseProvider(DbContextOptionsBuilder builder, string database);

    private sealed class ChecksContext(DbContextOptions<ChecksContext> options, ITenantContext tenant, IEnumerable<IModuleModel> models)
        : EolentDbContext(options, tenant, null, models);

    private ChecksContext Context(string database)
    {
        var builder = new DbContextOptionsBuilder<ChecksContext>();
        UseProvider(builder, database);
        return new ChecksContext(builder.Options, new AmbientTenantContext(), [new PartyChecksModel()]);
    }

    private static PartyCheck Check(Guid company, string provider, string result, DateTimeOffset at, string number = "12345678")
        => new() { Id = Guid.CreateVersion7(), CompanyId = company, Provider = provider, Number = number, Result = result, CheckedAt = at, CreatedAt = at };

    [Fact]
    [Trait("requirement", "R1")]
    public async Task A_provider_and_a_result_outside_their_sets_are_refused()
    {
        var database = Guid.NewGuid().ToString();
        using var tenant = AmbientTenantContext.Use(TenantA);
        await using var provider = Context(database);
        provider.Add(Check(Guid.NewGuid(), "other", "valid", DateTimeOffset.UtcNow));
        await Assert.ThrowsAnyAsync<Exception>(() => provider.SaveChangesAsync());

        await using var result = Context(database);
        result.Add(Check(Guid.NewGuid(), "ares", "maybe", DateTimeOffset.UtcNow));
        await Assert.ThrowsAnyAsync<Exception>(() => result.SaveChangesAsync());
    }

    [Fact]
    [Trait("requirement", "R3,R4,W4,W5")]
    public async Task The_queries_select_by_the_newest_row_and_stay_in_the_tenant()
    {
        var database = Guid.NewGuid().ToString();
        var start = new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero);
        Guid recovered = Guid.NewGuid(), failing = Guid.NewGuid(), old = Guid.NewGuid();
        using (AmbientTenantContext.Use(TenantB))
        {
            await using var db = Context(database);
            db.Add(Check(Guid.NewGuid(), "ares", "unavailable", start));
            await db.SaveChangesAsync();
        }

        using var tenant = AmbientTenantContext.Use(TenantA);
        await using (var db = Context(database))
        {
            db.AddRange(
                Check(recovered, "ares", "unavailable", start),
                Check(recovered, "ares", "valid", start.AddDays(10)),
                Check(failing, "vies", "valid", start, "CZ12345678"),
                Check(failing, "vies", "unavailable", start.AddDays(1), "CZ12345678"),
                Check(old, "ares", "invalid", start.AddDays(2)));
            await db.SaveChangesAsync();
        }

        await using var read = Context(database);
        var store = new EfPartyCheckStore(read);
        var none = CancellationToken.None;
        Assert.Equal([new CheckSubject(failing, "vies")], await store.UnavailableAsync(none));
        Assert.Equal([new CheckSubject(old, "ares"), new CheckSubject(recovered, "ares")], await store.AnsweredBeforeAsync(start.AddDays(20), none));
        Assert.Equal([new CheckSubject(old, "ares")], await store.AnsweredBeforeAsync(start.AddDays(5), none));
        Assert.Equal("valid", (await store.NewestAnsweredAsync(failing, "vies", "CZ12345678", none))!.Result);
        Assert.Null(await store.NewestAnsweredAsync(failing, "vies", "CZ87654321", none));
        Assert.Equal("unavailable", (await store.NewestAsync(failing, "vies", none))!.Result);

        var all = new CheckFilter([], [], []);
        Assert.Equal(5, await store.CountAsync(all, none));
        var first = await store.ListAsync(all, null, 2, none);
        var rest = await store.ListAsync(all, new CheckPosition(first[1].CheckedAt, first[1].Id), 10, none);
        Assert.Equal(3, first.Count);
        Assert.Equal(3, rest.Count);
        Assert.Equal(first[2].Id, rest[0].Id);
        Assert.Equal(2, (await store.ListAsync(new CheckFilter(["unavailable"], [recovered, failing], ["ares", "vies"]), null, 10, none)).Count);
    }

    [Fact]
    [Trait("requirement", "R3")]
    public async Task Rows_of_the_same_instant_are_paged_without_loss()
    {
        var database = Guid.NewGuid().ToString();
        var at = new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero);
        using var tenant = AmbientTenantContext.Use(TenantA);
        await using (var db = Context(database))
        {
            db.AddRange(Enumerable.Range(0, 5).Select(_ => Check(Guid.NewGuid(), "ares", "valid", at)));
            await db.SaveChangesAsync();
        }

        await using var read = Context(database);
        var store = new EfPartyCheckStore(read);
        var seen = new HashSet<Guid>();
        CheckPosition? after = null;
        for (var page = 0; page < 5; page++)
        {
            var found = await store.ListAsync(new CheckFilter([], [], []), after, 1, CancellationToken.None);
            seen.Add(found[0].Id);
            after = new CheckPosition(found[0].CheckedAt, found[0].Id);
        }

        Assert.Equal(5, seen.Count);
    }
}
