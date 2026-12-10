namespace Eolent.PartyChecks.Application;

/// <summary>The names of the settings of the module (PRD S1 to S3).</summary>
public static class PartyChecksSettings
{
    /// <summary>The registers a tenant uses, comma-separated; empty (the default) switches every call off.</summary>
    public const string Providers = "PartyChecks.Providers";

    /// <summary>Whether old results are checked again.</summary>
    public const string RecheckEnabled = "PartyChecks.Recheck.Enabled";

    /// <summary>After how many days a result is old.</summary>
    public const string RecheckDays = "PartyChecks.Recheck.Days";

    /// <summary>The base address of VIES, a setting of the deployment.</summary>
    public const string ViesBaseAddress = "PartyChecks.Vies.BaseAddress";

    /// <summary>The base address of ARES, a setting of the deployment.</summary>
    public const string AresBaseAddress = "PartyChecks.Ares.BaseAddress";
}
