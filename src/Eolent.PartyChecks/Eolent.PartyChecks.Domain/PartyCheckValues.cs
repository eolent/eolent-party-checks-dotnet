namespace Eolent.PartyChecks.Domain;

/// <summary>The registers of version 1 (PRD section 3).</summary>
public static class CheckProviders
{
    /// <summary>The EU VAT number check.</summary>
    public const string Vies = "vies";

    /// <summary>The Czech business register.</summary>
    public const string Ares = "ares";
}

/// <summary>What a check found (PRD section 3).</summary>
public static class CheckResults
{
    /// <summary>The register confirms the number.</summary>
    public const string Valid = "valid";

    /// <summary>The register rejects the number.</summary>
    public const string Invalid = "invalid";

    /// <summary>The register could not answer.</summary>
    public const string Unavailable = "unavailable";
}
