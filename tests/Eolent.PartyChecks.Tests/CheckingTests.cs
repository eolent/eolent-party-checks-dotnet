using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Testing;
using Eolent.PartyChecks.Application;

namespace Eolent.PartyChecks.Tests;

/// <summary>When a check runs and what is stored, from the events of Parties and from the jobs.</summary>
public sealed class CheckingTests : IAsyncLifetime, IAsyncDisposable
{
    private readonly PartyChecksHost _host = new();

    public Task InitializeAsync() => _host.SwitchOnAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    ValueTask IAsyncDisposable.DisposeAsync() => _host.DisposeAsync();

    [Fact]
    [Trait("requirement", "W1,N2")]
    public async Task A_company_is_saved_while_the_registers_fail_and_the_check_is_queued()
    {
        var (id, etag) = await _host.CreateCompanyAsync("12345678", "CZ12345678");

        // Saved, and nothing asked yet: the check waits in the outbox.
        Assert.Empty(_host.Registers.Requests);
        await _host.DeliverAsync();
        var rows = await _host.RowsAsync();
        Assert.Equal(["ares", "vies"], rows.Select(r => r.Provider).Order());
        Assert.All(rows, r => Assert.Equal(("unavailable", "no answer"), (r.Result, r.Error)));

        await _host.ChangeCompanyAsync(id, etag, patch: new { name = "Renamed" });
        await _host.DeliverAsync();
        Assert.Equal(2, (await _host.RowsAsync()).Count);
    }

    [Fact]
    [Trait("requirement", "W1")]
    public async Task Only_a_changed_number_is_checked_again()
    {
        _host.Registers.Vies("valid.json");
        _host.Registers.Ares("valid.json");
        var (id, etag) = await _host.CreateCompanyAsync("12345678", "CZ12345678");
        await _host.DeliverAsync();

        etag = await _host.ChangeCompanyAsync(id, etag, patch: new { name = "Renamed" });
        await _host.DeliverAsync();
        Assert.Equal(2, _host.Registers.Requests.Count);

        await _host.ChangeCompanyAsync(id, etag, patch: new { taxNumber = "CZ87654321" });
        await _host.DeliverAsync();
        Assert.Equal((1, 2), (_host.Registers.Calls("ares"), _host.Registers.Calls("vies")));
        Assert.Equal("CZ87654321", (await _host.RowsAsync())[^1].Number);
    }

    [Fact]
    [Trait("requirement", "W1")]
    public async Task A_company_with_no_number_is_not_checked()
    {
        await _host.CreateCompanyAsync();
        await _host.DeliverAsync();
        Assert.Empty(_host.Registers.Requests);
        Assert.Empty(await _host.RowsAsync());
    }

    [Fact]
    [Trait("requirement", "S1")]
    public async Task With_no_register_named_nothing_is_asked_or_queued_by_events_the_person_or_the_jobs()
    {
        await using var host = new PartyChecksHost();
        var (id, _) = await host.CreateCompanyAsync("12345678", "CZ12345678");
        await host.DeliverAsync();
        var response = await host.CheckNowAsync(id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await PartyChecksHost.ReadAsync(response)).GetProperty("providers").GetArrayLength());
        await host.RunJobAsync<RetryChecksJob>();
        Assert.Empty(host.Registers.Requests);
        Assert.Empty(await host.RowsAsync());

        // Switched off after a failed check: the retry job is silent too.
        await _host.CreateCompanyAsync("12345678");
        await _host.DeliverAsync();
        var asked = _host.Registers.Requests.Count;
        await _host.SetAsync(PartyChecksSettings.Providers, "");
        await _host.RunJobAsync<RetryChecksJob>();
        Assert.Equal(asked, _host.Registers.Requests.Count);
    }

    [Fact]
    [Trait("requirement", "S1")]
    public async Task Only_the_registers_the_tenant_names_are_asked()
    {
        await _host.SetAsync(PartyChecksSettings.Providers, " ARES ");
        _host.Registers.Ares("valid.json");
        await _host.CreateCompanyAsync("12345678", "CZ12345678");
        await _host.DeliverAsync();
        Assert.Equal((1, 0), (_host.Registers.Calls("ares"), _host.Registers.Calls("vies")));
    }

    [Fact]
    [Trait("requirement", "S3")]
    public async Task The_address_of_a_register_is_a_setting_of_the_deployment()
    {
        _host.Registers.Vies("valid.json");
        _host.Registers.Ares("valid.json");
        await _host.CreateCompanyAsync("12345678", "CZ12345678");
        await _host.DeliverAsync();
        Assert.Contains(new Uri("https://ares.gov.cz/ekonomicke-subjekty-v-be/rest/ekonomicke-subjekty/12345678"), _host.Registers.Requests);
        Assert.Contains(new Uri("https://ec.europa.eu/taxation_customs/vies/rest-api/ms/CZ/vat/12345678"), _host.Registers.Requests);

        await _host.SetAsync(PartyChecksSettings.AresBaseAddress, "https://ares.test/rest");
        await _host.CreateCompanyAsync("87654321", name: "Second");
        await _host.DeliverAsync();
        Assert.Contains(new Uri("https://ares.test/rest/ekonomicke-subjekty/87654321"), _host.Registers.Requests);
    }

    [Theory]
    [Trait("requirement", "R1")]
    [InlineData("valid.json", "valid", "Example Trading s.r.o.", "Vzorova 1, 602 00 Brno")]
    [InlineData("valid-undisclosed.json", "valid", null, null)]
    [InlineData("invalid.json", "invalid", null, null)]
    public async Task Each_answer_of_VIES_is_stored(string file, string result, string? name, string? address)
    {
        _host.Registers.Vies(file);
        var (id, _) = await _host.CreateCompanyAsync(taxNumber: "CZ12345678");
        await _host.DeliverAsync();
        var row = Assert.Single(await _host.RowsAsync());
        Assert.Equal((id, "vies", "CZ12345678", result, name, address, (string?)null), (row.CompanyId, row.Provider, row.Number, row.Result, row.RegisterName, row.RegisterAddress, row.Error));
        Assert.NotEqual(default, row.CheckedAt);
    }

    [Theory]
    [Trait("requirement", "R1,N3")]
    [InlineData("valid.json", HttpStatusCode.OK, "valid", "Example Trading s.r.o.", "Vzorova 1, 602 00 Brno")]
    [InlineData("not-found.json", HttpStatusCode.NotFound, "invalid", null, null)]
    public async Task Each_answer_of_ARES_is_stored(string file, HttpStatusCode status, string result, string? name, string? address)
    {
        _host.Registers.Ares(file, status);
        await _host.CreateCompanyAsync("12345678");
        await _host.DeliverAsync();
        var row = Assert.Single(await _host.RowsAsync());
        Assert.Equal(("ares", "12345678", result, name, address), (row.Provider, row.Number, row.Result, row.RegisterName, row.RegisterAddress));

        // An unknown number is an answer: the retry job does not ask again.
        await _host.RunJobAsync<RetryChecksJob>();
        Assert.Single(_host.Registers.Requests);
    }

    [Theory]
    [Trait("requirement", "N3")]
    [InlineData("invalid-input.json", "invalid", null)]
    [InlineData("ms-unavailable.json", "unavailable", "MS_UNAVAILABLE")]
    public async Task A_rejected_input_is_invalid_and_a_register_that_cannot_answer_is_unavailable(string file, string result, string? error)
    {
        _host.Registers.Vies(file);
        await _host.CreateCompanyAsync(taxNumber: "CZ12345678");
        await _host.DeliverAsync();
        var row = Assert.Single(await _host.RowsAsync());
        Assert.Equal((result, error), (row.Result, row.Error));
    }

    [Theory]
    [Trait("requirement", "N1,N3")]
    [InlineData(HttpStatusCode.InternalServerError, "{}", "http 500", 3)] // Two retries of the call (the outgoing call convention).
    [InlineData(HttpStatusCode.TooManyRequests, "{}", "rate limited", 3)]
    [InlineData(HttpStatusCode.OK, "<html>maintenance</html>", "malformed answer", 1)]
    [InlineData(HttpStatusCode.OK, "{}", "malformed answer", 1)]
    [InlineData(HttpStatusCode.OK, "[]", "malformed answer", 1)]
    public async Task An_outage_a_limit_or_a_malformed_answer_is_unavailable(HttpStatusCode status, string body, string error, int calls)
    {
        _host.Registers.Body("vies", body, status);
        _host.Registers.Body("ares", body, status);
        await _host.CreateCompanyAsync("12345678", "CZ12345678");
        await _host.DeliverAsync();
        Assert.All(await _host.RowsAsync(), r => Assert.Equal(("unavailable", error), (r.Result, r.Error)));
        Assert.Equal((calls, calls), (_host.Registers.Calls("ares"), _host.Registers.Calls("vies")));
    }

    [Fact]
    [Trait("requirement", "N1")]
    public async Task A_timeout_is_unavailable()
    {
        _host.Registers.Answer("vies", async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return RecordedRegisters.Response("{}");
        });
        await _host.CreateCompanyAsync(taxNumber: "CZ12345678");
        await _host.DeliverAsync();
        var row = Assert.Single(await _host.RowsAsync());
        Assert.Equal(("unavailable", "timeout"), (row.Result, row.Error));
    }

    [Fact]
    [Trait("requirement", "W4")]
    public async Task The_retry_job_asks_again_where_the_newest_result_is_unavailable_and_skips_a_deactivated_company()
    {
        var (id, etag) = await _host.CreateCompanyAsync("12345678");
        var (gone, goneTag) = await _host.CreateCompanyAsync("87654321", name: "Gone");
        await _host.DeliverAsync();

        // The company is editable during the outage, and the retry later stores the result.
        await _host.ChangeCompanyAsync(id, etag, patch: new { name = "Edited during the outage" });
        await _host.ChangeCompanyAsync(gone, goneTag, "deactivate");
        await _host.DeliverAsync();
        _host.Registers.Ares("valid.json");
        var before = _host.Registers.Requests.Count;

        _host.Clock.Advance(TimeSpan.FromHours(1));
        await _host.RunJobAsync<RetryChecksJob>();
        Assert.Equal(before + 1, _host.Registers.Requests.Count);
        Assert.Equal("valid", (await _host.RowsAsync()).Last(r => r.CompanyId == id).Result);

        // The older "unavailable" row of a company that has an answer is not retried.
        await _host.RunJobAsync<RetryChecksJob>();
        Assert.Equal(before + 1, _host.Registers.Requests.Count);
    }

    [Fact]
    [Trait("requirement", "W5,S2")]
    public async Task Old_results_are_checked_again_only_when_switched_on()
    {
        _host.Registers.Ares("valid.json");
        await _host.CreateCompanyAsync("12345678");
        await _host.DeliverAsync();

        _host.Clock.Advance(TimeSpan.FromDays(31));
        await _host.RunJobAsync<RecheckJob>();
        Assert.Single(_host.Registers.Requests);

        await _host.SetAsync(PartyChecksSettings.RecheckEnabled, true);
        await _host.RunJobAsync<RecheckJob>();
        Assert.Equal(2, _host.Registers.Requests.Count);

        // Now fresh; after the 30 days of the default it is old, with another number of days it is old sooner.
        _host.Clock.Advance(TimeSpan.FromDays(8));
        await _host.RunJobAsync<RecheckJob>();
        Assert.Equal(2, _host.Registers.Requests.Count);
        await _host.SetAsync(PartyChecksSettings.RecheckDays, 7);
        await _host.RunJobAsync<RecheckJob>();
        Assert.Equal(3, _host.Registers.Requests.Count);
    }

    [Fact]
    [Trait("requirement", "R4")]
    public async Task A_number_that_was_valid_and_is_now_invalid_publishes_once()
    {
        _host.Registers.Ares("valid.json");
        var (id, _) = await _host.CreateCompanyAsync("12345678", name: "A person trading");
        await _host.DeliverAsync();

        async Task CheckAsync()
        {
            _host.Clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(HttpStatusCode.OK, (await _host.CheckNowAsync(id)).StatusCode);
            await _host.DeliverAsync();
        }

        // Unavailable is not a change: it publishes nothing and is looked past.
        _host.Registers.Body("ares", "{}", HttpStatusCode.ServiceUnavailable);
        await CheckAsync();
        Assert.Empty(_host.Published);

        _host.Registers.Ares("not-found.json", HttpStatusCode.NotFound);
        await CheckAsync();
        await CheckAsync();
        var published = Assert.Single(_host.Published);
        Assert.Equal(ConformanceFixture.TenantA, published.TenantId);
        var invalid = (await _host.RowsAsync()).First(r => r.Result == "invalid");
        Assert.Equal(invalid.Id, published.Data.GetProperty("checkId").GetGuid());
        Assert.Equal(id, published.Data.GetProperty("companyId").GetGuid());
        Assert.Equal("ares", published.Data.GetProperty("provider").GetString());
        Assert.Equal(["checkId", "companyId", "provider"], published.Data.EnumerateObject().Select(p => p.Name).Order());
    }

    [Fact]
    [Trait("requirement", "R4")]
    public async Task Another_number_that_is_invalid_is_no_change_of_the_old_one()
    {
        _host.Registers.Ares("valid.json");
        var (id, etag) = await _host.CreateCompanyAsync("12345678");
        await _host.DeliverAsync();
        _host.Registers.Ares("not-found.json", HttpStatusCode.NotFound);
        await _host.ChangeCompanyAsync(id, etag, patch: new { registrationNumber = "87654321" });
        await _host.DeliverAsync();
        Assert.Equal(["valid", "invalid"], (await _host.RowsAsync()).Select(r => r.Result));
        Assert.Empty(_host.Published);
    }

    [Fact]
    [Trait("requirement", "R5,W4,W5")]
    public async Task A_deactivated_company_is_not_checked_by_an_event_a_person_or_a_job()
    {
        var (id, etag) = await _host.CreateCompanyAsync("12345678");
        await _host.DeliverAsync();
        etag = await _host.ChangeCompanyAsync(id, etag, "deactivate");
        await _host.ChangeCompanyAsync(id, etag, patch: new { registrationNumber = "87654321" });
        await _host.DeliverAsync();
        var asked = _host.Registers.Requests.Count;

        var response = await _host.CheckNowAsync(id);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("PartyChecks.Check.CompanyNotActive", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await _host.SetAsync(PartyChecksSettings.RecheckEnabled, true);
        _host.Clock.Advance(TimeSpan.FromDays(31));
        await _host.RunJobAsync<RetryChecksJob>();
        await _host.RunJobAsync<RecheckJob>();
        Assert.Equal(asked, _host.Registers.Requests.Count);
    }

    [Fact]
    [Trait("requirement", "R5")]
    public async Task Erasing_a_company_removes_its_numbers_names_addresses_and_errors_and_ends_its_checks()
    {
        _host.Registers.Vies("valid.json");
        var (id, etag) = await _host.CreateCompanyAsync("12345678", "CZ12345678");
        await _host.DeliverAsync();
        await _host.ChangeCompanyAsync(id, etag, "erase");
        await _host.DeliverAsync();

        var rows = await _host.RowsAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal((null, null, null, null), (r.Number, r.RegisterName, r.RegisterAddress, r.Error)));
        var asked = _host.Registers.Requests.Count;
        Assert.Equal(HttpStatusCode.BadRequest, (await _host.CheckNowAsync(id)).StatusCode);
        await _host.RunJobAsync<RetryChecksJob>();
        Assert.Equal(asked, _host.Registers.Requests.Count);
    }

    [Fact]
    [Trait("requirement", "R5")]
    public async Task An_answer_that_arrives_after_the_company_was_deactivated_is_not_kept()
    {
        var (id, etag) = await _host.CreateCompanyAsync("12345678");
        _host.Registers.Answer("ares", async _ =>
        {
            await _host.ChangeCompanyAsync(id, etag, "deactivate");
            return RecordedRegisters.Response("""{"ico":"12345678","obchodniJmeno":"Example"}""");
        });
        await _host.DeliverAsync();
        Assert.Single(_host.Registers.Requests);
        Assert.Empty(await _host.RowsAsync());
    }
}
