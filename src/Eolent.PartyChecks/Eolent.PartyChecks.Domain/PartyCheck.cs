using System;
using Eolent.Kernel.Tenants;

namespace Eolent.PartyChecks.Domain;

/// <summary>
/// One question to one register about one number of one company, and what it answered (ERD section 3). A row is written once and never changed, except by the erasure of its company.
/// </summary>
public sealed class PartyCheck : ITenantScoped
{
    /// <summary>The identifier, a UUIDv7.</summary>
    public Guid Id { get; set; }

    /// <summary>The tenant; the data layer stamps it.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The company in the Parties module. No foreign key: modules do not join (hub ADR 0009).</summary>
    public Guid CompanyId { get; set; }

    /// <summary>See <see cref="CheckProviders"/>.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>The number as it was sent to the register; null only after the company was erased.</summary>
    public string? Number { get; set; }

    /// <summary>When the register was asked.</summary>
    public DateTimeOffset CheckedAt { get; set; }

    /// <summary>See <see cref="CheckResults"/>.</summary>
    public string Result { get; set; } = CheckResults.Unavailable;

    /// <summary>The name the register returned.</summary>
    public string? RegisterName { get; set; }

    /// <summary>The address the register returned.</summary>
    public string? RegisterAddress { get; set; }

    /// <summary>A short reason for <see cref="CheckResults.Unavailable"/>: never a stack trace or a body.</summary>
    public string? Error { get; set; }

    /// <summary>When the row was written.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Removes what identifies a person from the row (R5): a number of a sole trader does.</summary>
    public void Erase()
    {
        Number = null;
        RegisterName = null;
        RegisterAddress = null;
        Error = null;
    }
}
