using System;
using Eolent.Kernel.Data;
using Eolent.Kernel.Modules;
using Eolent.PartyChecks.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Eolent.PartyChecks.Api;

/// <summary>The Party checks module. Add it with <c>builder.AddModule(new PartyChecksModule())</c> next to the Parties module.</summary>
public sealed class PartyChecksModule : EolentModule
{
    /// <inheritdoc />
    public override void ConfigureServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IModuleModel, PartyChecksModel>());
    }
}
