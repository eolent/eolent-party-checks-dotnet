using System.Threading;
using System.Threading.Tasks;

namespace Eolent.PartyChecks.Application;

/// <summary>What a register answered. A rejection is a result; only a register that could not answer is <c>unavailable</c> (PRD N3).</summary>
/// <param name="Result"><c>valid</c>, <c>invalid</c> or <c>unavailable</c>.</param>
/// <param name="Name">The name the register returned, or null.</param>
/// <param name="Address">The address the register returned, or null.</param>
/// <param name="Error">A short reason for <c>unavailable</c>, or null.</param>
public sealed record RegisterAnswer(string Result, string? Name = null, string? Address = null, string? Error = null);

/// <summary>A register behind one interface (PRD section 3).</summary>
public interface IPartyCheckProvider
{
    /// <summary><c>vies</c> or <c>ares</c>.</summary>
    string Name { get; }

    /// <summary>
    /// Asks about one number. It never throws for what the register or the network does (an outage, a timeout, an open circuit and a malformed answer are <c>unavailable</c>, PRD N1);
    /// it throws only when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    Task<RegisterAnswer> CheckAsync(string number, CancellationToken cancellationToken);
}
