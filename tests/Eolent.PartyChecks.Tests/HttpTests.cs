using System;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Eolent.Kernel.Testing;

namespace Eolent.PartyChecks.Tests;

/// <summary>What the operations do over HTTP: <em>Check now</em>, what the company screen reads, the list with its filter, permissions and the tenant boundary.</summary>
public sealed class HttpTests : IAsyncLifetime, IAsyncDisposable
{
    private readonly PartyChecksHost _host = new();

    public async Task InitializeAsync()
    {
        await _host.SwitchOnAsync();
        _host.Registers.Vies("invalid.json");
        _host.Registers.Ares("valid.json");
    }

    public Task DisposeAsync() => Task.CompletedTask;

    ValueTask IAsyncDisposable.DisposeAsync() => _host.DisposeAsync();

    private async Task<JsonElement> GetAsync(string url, Guid? subject = null)
    {
        var response = await _host.Client(subject ?? PartyChecksHost.Admin).GetAsync(new Uri(url, UriKind.Relative));
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync() + string.Join(Environment.NewLine, _host.Errors));
        return await PartyChecksHost.ReadAsync(response);
    }

    private static string[] Texts(JsonElement list, string property) => [.. list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(property).GetString()!)];

    [Fact]
    [Trait("requirement", "W3,R2")]
    public async Task A_person_checks_a_company_now_and_sees_the_newest_result_of_each_register()
    {
        var (id, _) = await _host.CreateCompanyAsync("12345678", "CZ12345678");
        var url = $"/api/v1/companies/{id}/party-checks";
        var empty = await GetAsync(url);
        Assert.Empty(Texts(empty, "result"));
        Assert.Equal(["ares", "vies"], empty.GetProperty("providers").EnumerateArray().Select(p => p.GetString()!));

        Assert.Equal(HttpStatusCode.OK, (await _host.CheckNowAsync(id)).StatusCode);
        _host.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await _host.CheckNowAsync(id);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var shown = await GetAsync(url, PartyChecksHost.Reader);
        Assert.Equal(["ares", "vies"], Texts(shown, "provider"));
        Assert.Equal(["valid", "invalid"], Texts(shown, "result"));
        var ares = shown.GetProperty("items")[0];
        Assert.Equal("Example Trading", ares.GetProperty("companyName").GetString());
        Assert.Equal("Example Trading s.r.o.", ares.GetProperty("registerName").GetString());
        Assert.Equal("Vzorova 1, 602 00 Brno", ares.GetProperty("registerAddress").GetString());
        Assert.True(ares.GetProperty("checkedAt").GetDateTimeOffset() > DateTimeOffset.UnixEpoch);
    }

    [Fact]
    [Trait("requirement", "R3")]
    public async Task The_checks_of_the_tenant_are_listed_newest_first_with_a_filter_on_the_result_in_pages()
    {
        var (first, _) = await _host.CreateCompanyAsync("12345678", "CZ12345678");
        await _host.DeliverAsync();
        _host.Clock.Advance(TimeSpan.FromMinutes(1));
        var (second, _) = await _host.CreateCompanyAsync("87654321", name: "Second");
        await _host.DeliverAsync();

        var all = await GetAsync("/api/v1/party-checks?includeTotal=true", PartyChecksHost.Reader);
        Assert.Equal(3, all.GetProperty("totalCount").GetInt32());
        Assert.Equal("Second", Texts(all, "companyName")[0]);
        Assert.Equal(["invalid"], Texts(await GetAsync("/api/v1/party-checks?filter[result]=invalid"), "result"));
        Assert.Equal(["ares", "ares"], Texts(await GetAsync("/api/v1/party-checks?filter[provider]=ares"), "provider"));
        Assert.Equal([second.ToString()], Texts(await GetAsync($"/api/v1/party-checks?filter[companyId]={second}"), "companyId"));

        var page = await GetAsync("/api/v1/party-checks?limit=2");
        var rest = await GetAsync($"/api/v1/party-checks?limit=2&cursor={Uri.EscapeDataString(page.GetProperty("nextCursor").GetString()!)}");
        Assert.Equal(JsonValueKind.Null, rest.GetProperty("nextCursor").ValueKind);
        Assert.Equal(3, Texts(page, "id").Concat(Texts(rest, "id")).Distinct().Count());

        foreach (var bad in new[] { "filter[result]=maybe", "filter[provider]=other", "sort=checkedAt", "cursor=nonsense" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _host.Client(PartyChecksHost.Admin).GetAsync(new Uri("/api/v1/party-checks?" + bad, UriKind.Relative))).StatusCode);
        }
    }

    [Fact]
    [Trait("requirement", "W3")]
    public async Task Check_now_needs_its_permission_and_another_tenant_sees_nothing()
    {
        var (id, _) = await _host.CreateCompanyAsync("12345678");
        await _host.DeliverAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.CheckNowAsync(id, PartyChecksHost.Reader)).StatusCode);

        var other = _host.Client(ConformanceFixture.UserB.Subject, ConformanceFixture.TenantB);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(new Uri($"/api/v1/companies/{id}/party-checks", UriKind.Relative))).StatusCode);
        var list = await PartyChecksHost.ReadAsync(await other.GetAsync(new Uri("/api/v1/party-checks", UriKind.Relative)));
        Assert.Empty(Texts(list, "id"));
        Assert.Equal(HttpStatusCode.NotFound, (await _host.CheckNowAsync(Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _host.Client(PartyChecksHost.Admin).GetAsync(new Uri("/api/v1/companies/nonsense/party-checks", UriKind.Relative))).StatusCode);
    }
}
