using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Events;
using Eolent.Kernel.Outbox;

namespace Eolent.PartyChecks.Application;

/// <summary>The events of Parties the module listens to (PRD section 7), with the one property of their data it reads (the company's id). They are text, as in the Parties manifest: the module depends on no code of Parties for them.</summary>
public static class PartiesEvents
{
    /// <summary>A company was created.</summary>
    public const string CompanyCreated = "parties.company.created";

    /// <summary>A company was changed.</summary>
    public const string CompanyUpdated = "parties.company.updated";

    /// <summary>A company was erased.</summary>
    public const string CompanyErased = "parties.company.erased";

    internal static Guid CompanyOf(EventEnvelope envelope) => Named(envelope, envelope.Data.Deserialize<ChangedData>(JsonSerializerOptions.Web)?.CompanyId);

    // The erased event of Parties names the record "id", the other company events "companyId".
    internal static Guid ErasedOf(EventEnvelope envelope) => Named(envelope, envelope.Data.Deserialize<ErasedData>(JsonSerializerOptions.Web)?.Id);

    private static Guid Named(EventEnvelope envelope, Guid? id)
        => id is { } found && found != Guid.Empty ? found : throw new InvalidOperationException($"The {envelope.Type} event names no company.");

    private sealed record ChangedData(Guid CompanyId);

    private sealed record ErasedData(Guid Id);
}

/// <summary>
/// Checks the numbers of a company that was created or changed (W1). The outbox is the queue: the event is delivered after the company is saved, outside its request (N2), and a delivery that is
/// repeated finds the check already made.
/// </summary>
public sealed class CompanyChangedSubscriber(PartyCheckService service) : IEventSubscriber
{
    /// <inheritdoc />
    public IReadOnlyCollection<string> EventTypes { get; } = [PartiesEvents.CompanyCreated, PartiesEvents.CompanyUpdated];

    /// <inheritdoc />
    public Task HandleAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return service.CheckChangedAsync(PartiesEvents.CompanyOf(envelope), cancellationToken);
    }
}

/// <summary>Removes what identifies the company from its checks when the company is erased (R5).</summary>
public sealed class CompanyErasedSubscriber(PartyCheckService service) : IEventSubscriber
{
    /// <inheritdoc />
    public IReadOnlyCollection<string> EventTypes { get; } = [PartiesEvents.CompanyErased];

    /// <inheritdoc />
    public Task HandleAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return service.EraseAsync(PartiesEvents.ErasedOf(envelope), cancellationToken);
    }
}
