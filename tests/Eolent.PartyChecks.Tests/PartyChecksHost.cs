using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Data;
using Eolent.Kernel.Events;
using Eolent.Kernel.Jobs;
using Eolent.Kernel.Modules;
using Eolent.Kernel.Outbox;
using Eolent.Kernel.Settings;
using Eolent.Kernel.Tenants;
using Eolent.Kernel.Testing;
using Eolent.Parties.Api;
using Eolent.PartyChecks.Api;
using Eolent.PartyChecks.Application;
using Eolent.PartyChecks.Contracts;
using Eolent.PartyChecks.Domain;
using Eolent.PartyChecks.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Eolent.PartyChecks.Tests;

/// <summary>
/// Parties and Party checks in a real pipeline (tenancy, authentication, permissions, errors, the data layer on the in-memory provider), the registers answered from recordings and the outbox
/// delivered when the test says so.
/// </summary>
public sealed class PartyChecksHost : IAsyncDisposable
{
    public static readonly Guid Admin = Guid.Parse("a0000000-0000-4000-8000-0000000000aa");

    public static readonly Guid Reader = Guid.Parse("a0000000-0000-4000-8000-0000000000bb");

    private readonly WebApplication _app;
    private readonly TestTokenIssuer _issuer = new();

    private sealed class Context(DbContextOptions<Context> options, ITenantContext tenant, IModuleCatalog catalog, IEnumerable<IModuleModel> models)
        : EolentDbContext(options, tenant, catalog, models);

    private sealed class Tenants : ITenantDirectory
    {
        private static readonly TenantInfo[] All = [new(ConformanceFixture.TenantA, "alpha", TenantStatus.Active), new(ConformanceFixture.TenantB, "beta", TenantStatus.Active)];

        public Task<TenantInfo?> FindByIdAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(All.FirstOrDefault(t => t.Id == id));

        public Task<TenantInfo?> FindBySlugAsync(string slug, CancellationToken cancellationToken) => Task.FromResult(All.FirstOrDefault(t => t.Slug == slug));
    }

    private sealed class Invalidations(List<EventEnvelope> published) : IEventSubscriber
    {
        public IReadOnlyCollection<string> EventTypes { get; } = [PartyCheckEvents.Invalidated];

        public Task HandleAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            published.Add(envelope);
            return Task.CompletedTask;
        }
    }

    public PartyChecksHost()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new Capture(Errors));
        builder.Configuration["Parties:TombstoneSecret"] = "test-secret-of-the-installation";
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddEolent(modules =>
        {
            modules.AddModule(new PartiesModule());
            modules.AddModule(new PartyChecksModule(new PartyChecksOptions
            {
                AttemptTimeout = TimeSpan.FromMilliseconds(200),
                TotalTimeout = TimeSpan.FromSeconds(2),
                RetryDelay = TimeSpan.FromMilliseconds(1),
            }));
        });
        builder.Services.AddEolentTenancy();
        builder.Services.AddSingleton<ITenantDirectory, Tenants>();
        builder.Services.AddEolentAuthorization(options => options.HostPrincipalsMayHoldTenantPermissions = true);
        var grants = new InMemoryGrantStore();
        grants.Set(Admin, ConformanceFixture.TenantA, true);
        grants.Set(Reader, ConformanceFixture.TenantA, false, "PartyChecks.Checks.Read");
        grants.Set(ConformanceFixture.UserB.Subject, ConformanceFixture.TenantB, true);
        builder.Services.AddSingleton<IGrantStore>(grants);
        builder.Services.AddSingleton<IFeatureOverrideStore, InMemoryFeatureOverrideStore>();
        builder.Services.AddSingleton<ISettingStore, InMemorySettingStore>();
        builder.Services.AddEolentSettings();
        builder.Services.AddEolentListQueries();
        var database = Guid.NewGuid().ToString();
        builder.Services.AddEolentData<Context>((_, options) => options.UseInMemoryDatabase(database));
        builder.Services.AddEolentOutbox();
        builder.Services.AddEolentTestAuthentication(_issuer);
        builder.Services.AddScoped<IEventSubscriber>(_ => new Invalidations(Published));

        // The network of both clients is the recordings.
        foreach (var client in new[] { ViesRegister.ClientName, AresRegister.ClientName })
        {
            builder.Services.AddHttpClient(client).ConfigurePrimaryHttpMessageHandler(() => Registers);
        }

        // The test delivers the outbox itself, so that what is queued and what is done can be told apart.
        foreach (var service in builder.Services.Where(static d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(OutboxDispatcherService)).ToList())
        {
            builder.Services.Remove(service);
        }

        _app = builder.Build();
        _app.UseEolentProblemDetails();
        _app.UseRouting();
        _app.UseAuthentication();
        _app.UseEolentAuthenticationCheck();
        _app.UseEolentTenancy();
        _app.UseEolentAuthorization();
        _app.MapEolentParties();
        _app.MapEolentPartyChecks();
        _app.MapEolentOpenApi(options => options.Title = "Eolent Party checks");
        _app.StartAsync().GetAwaiter().GetResult();
    }

    public FakeClock Clock { get; } = new();

    public RecordedRegisters Registers { get; } = new();

    public List<string> Errors { get; } = [];

    public List<EventEnvelope> Published { get; } = [];

    public IServiceProvider Services => _app.Services;

    private sealed class Capture(List<string> errors) : ILoggerProvider
    {
        // The resilience pipeline logs every failed attempt as an error; the outage tests are full of those, and they are not a failure of the module. A delivery that failed is logged as a warning.
        public ILogger CreateLogger(string categoryName) => categoryName == "Polly"
            ? NullLogger.Instance
            : new Sink(errors, categoryName.Contains("OutboxDispatcher", StringComparison.Ordinal) ? LogLevel.Warning : LogLevel.Error);

        public void Dispose()
        {
        }

        private sealed class Sink(List<string> errors, LogLevel from) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= from;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    errors.Add(exception?.ToString() ?? formatter(state, exception));
                }
            }
        }
    }

    public HttpClient Client(Guid subject, Guid? tenant = null)
    {
        var client = _app.GetTestClient();
        var principal = new TestPrincipal("test", subject, tenant ?? ConformanceFixture.TenantA);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _issuer.Issue(principal));
        return client;
    }

    /// <summary>Delivers everything the outbox holds, events published by a delivery included.</summary>
    public async Task DeliverAsync()
    {
        var dispatcher = Services.GetRequiredService<OutboxDispatcher>();
        while (await dispatcher.DispatchDueAsync(CancellationToken.None) > 0)
        {
        }

        Assert.True(Errors.Count == 0, string.Join(Environment.NewLine, Errors));
    }

    public async Task SetAsync(string name, object value, Guid? tenant = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var settings = scope.ServiceProvider.GetRequiredService<ISettings>();
        var level = name.EndsWith("BaseAddress", StringComparison.Ordinal) ? SettingLevel.Global : SettingLevel.Tenant;
        var context = level == SettingLevel.Global ? SettingContext.Global : new SettingContext(tenant ?? ConformanceFixture.TenantA);
        await settings.SetAsync(name, level, value, context);
    }

    public Task SwitchOnAsync() => SetAsync(PartyChecksSettings.Providers, "vies,ares");

    public async Task RunJobAsync<TJob>()
        where TJob : IJob
    {
        using var tenant = AmbientTenantContext.Use(ConformanceFixture.TenantA);
        await using var scope = Services.CreateAsyncScope();
        var context = new JobContext("test", Guid.NewGuid(), ConformanceFixture.TenantA, Clock.GetUtcNow(), JobTrigger.Schedule, 1, 3);
        await scope.ServiceProvider.GetRequiredService<TJob>().RunAsync(context, CancellationToken.None);
    }

    /// <summary>The rows of tenant A, oldest first.</summary>
    public async Task<List<PartyCheck>> RowsAsync()
    {
        using var tenant = AmbientTenantContext.Use(ConformanceFixture.TenantA);
        await using var scope = Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<EolentDbContext>().Set<PartyCheck>().AsNoTracking().OrderBy(r => r.CheckedAt).ThenBy(r => r.Provider).ToListAsync();
    }

    public static StringContent Json(object body, string contentType = "application/json") => new(JsonSerializer.Serialize(body), Encoding.UTF8, contentType);

    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public async Task<(Guid Id, string ETag)> CreateCompanyAsync(string? registrationNumber = null, string? taxNumber = null, string? country = "CZ", string name = "Example Trading")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/companies") { Content = Json(new { name, kind = "legalEntity", registrationNumber, taxNumber, country }) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await Client(Admin).SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return ((await ReadAsync(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    /// <summary>A change of a company that needs its version: PATCH, or an action such as <c>deactivate</c> and <c>erase</c>.</summary>
    public async Task<string> ChangeCompanyAsync(Guid id, string etag, string? action = null, object? patch = null)
    {
        var request = new HttpRequestMessage(action is null ? HttpMethod.Patch : HttpMethod.Post, $"/api/v1/companies/{id}" + (action is null ? string.Empty : "/" + action));
        if (patch is not null)
        {
            request.Content = Json(patch, "application/merge-patch+json");
        }

        request.Headers.TryAddWithoutValidation("If-Match", etag);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await Client(Admin).SendAsync(request);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return response.Headers.ETag!.Tag;
    }

    public async Task<HttpResponseMessage> CheckNowAsync(Guid companyId, Guid? subject = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/companies/{companyId}/party-checks");
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await Client(subject ?? Admin).SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _issuer.Dispose();
    }
}
