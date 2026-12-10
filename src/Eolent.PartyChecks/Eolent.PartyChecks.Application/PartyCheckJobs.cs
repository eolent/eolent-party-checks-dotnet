using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Jobs;

namespace Eolent.PartyChecks.Application;

/// <summary>Hourly, per tenant: asks again about every company whose last result is <c>unavailable</c> (W4). The waits between the attempts of one call and the circuit breaker are the register's client's.</summary>
public sealed class RetryChecksJob(PartyCheckService service) : IJob
{
    /// <summary>The name in the manifest.</summary>
    public const string Name = "PartyChecks.Retry";

    /// <inheritdoc />
    public Task RunAsync(JobContext context, CancellationToken cancellationToken) => service.RetryAsync(cancellationToken);
}

/// <summary>Daily, per tenant: asks again about old results, only while the tenant has switched it on (W5).</summary>
public sealed class RecheckJob(PartyCheckService service) : IJob
{
    /// <summary>The name in the manifest.</summary>
    public const string Name = "PartyChecks.Recheck";

    /// <inheritdoc />
    public Task RunAsync(JobContext context, CancellationToken cancellationToken) => service.RecheckAsync(cancellationToken);
}
