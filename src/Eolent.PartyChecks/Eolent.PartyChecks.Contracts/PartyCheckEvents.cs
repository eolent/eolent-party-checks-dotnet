using System;

namespace Eolent.PartyChecks.Contracts;

/// <summary>The events of the Party checks module (PRD section 7).</summary>
public static class PartyCheckEvents
{
    /// <summary>A number that a register said was valid is now said to be invalid (R4).</summary>
    public const string Invalidated = "party-checks.check.invalidated";
}

/// <summary>The data of <see cref="PartyCheckEvents.Invalidated"/>. It holds no name and no address: a company of kind <c>naturalPerson</c> is a person's name. The tenant is the envelope's.</summary>
/// <param name="CheckId">The check that found the number invalid.</param>
/// <param name="CompanyId">The company in the Parties module.</param>
/// <param name="Provider">The register: <c>vies</c> or <c>ares</c>.</param>
public sealed record PartyCheckInvalidatedData(Guid CheckId, Guid CompanyId, string Provider);
