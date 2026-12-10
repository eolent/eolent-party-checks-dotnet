using System;
using Eolent.Kernel.Data;
using Eolent.Kernel.Http;
using Eolent.Kernel.Jobs;
using Eolent.Kernel.Modules;
using Eolent.Kernel.Outbox;
using Eolent.PartyChecks.Application;
using Eolent.PartyChecks.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Eolent.PartyChecks.Api;

/// <summary>How long a call to a register may take. The calls are made while the events of the outbox are delivered, so the defaults are short.</summary>
public sealed class PartyChecksOptions
{
    /// <summary>The time one attempt may take.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The time a call may take with its retries.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>The first wait before a retry.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);
}

/// <summary>
/// The Party checks module: it asks VIES and ARES about the numbers of the companies of Parties. Add it with <c>builder.AddModule(new PartyChecksModule())</c> next to the Parties module, in a host
/// with the data layer, <c>AddEolentOutbox()</c>, <c>AddEolentSettings()</c> and <c>AddEolentListQueries()</c>; the two jobs run where the host runs the scheduler (<c>AddEolentJobs()</c> and the
/// jobs module). Map the operations with <c>endpoints.MapEolentPartyChecks()</c>. No register is called until a tenant names one in the setting <c>PartyChecks.Providers</c>.
/// </summary>
public sealed class PartyChecksModule : EolentModule
{
    private readonly PartyChecksOptions _options;

    /// <summary>Creates the module with the default options.</summary>
    public PartyChecksModule()
        : this(new PartyChecksOptions())
    {
    }

    /// <summary>Creates the module with <paramref name="options"/>.</summary>
    public PartyChecksModule(PartyChecksOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc />
    public override void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, PartyChecksModel>());
        services.TryAddScoped<IPartyCheckStore, EfPartyCheckStore>();
        services.TryAddScoped<PartyCheckService>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IEventSubscriber, CompanyChangedSubscriber>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IEventSubscriber, CompanyErasedSubscriber>());
        services.AddEolentJob<RetryChecksJob>(RetryChecksJob.Name);
        services.AddEolentJob<RecheckJob>(RecheckJob.Name);

        AddRegister<ViesRegister>(services, ViesRegister.ClientName, PartyChecksSettings.ViesBaseAddress);
        AddRegister<AresRegister>(services, AresRegister.ClientName, PartyChecksSettings.AresBaseAddress);
    }

    // Each register has a client of its own, so a circuit that opens for one never closes the door of the other.
    private void AddRegister<TRegister>(IServiceCollection services, string name, string baseAddressSetting)
        where TRegister : class, IPartyCheckProvider
    {
        services.AddEolentHttpClient<TRegister, TRegister>(name, client =>
        {
            client.BaseAddressSetting = baseAddressSetting;
            client.AttemptTimeout = _options.AttemptTimeout;
            client.TotalTimeout = _options.TotalTimeout;
            client.RetryDelay = _options.RetryDelay;
        });
        services.AddScoped<IPartyCheckProvider>(static provider => provider.GetRequiredService<TRegister>());
    }
}
