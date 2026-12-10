using System;
using System.Collections.Generic;
using System.Linq;

namespace Eolent.PartyChecks.Domain;

/// <summary>Which register applies to a company, and the number as it is sent (PRD W2).</summary>
public static class RegisterNumbers
{
    // The member states as VIES writes them: Greece is EL, not the ISO code GR.
    private static readonly HashSet<string> ViesCountries = new(
        ["AT", "BE", "BG", "CY", "CZ", "DE", "DK", "EE", "EL", "ES", "FI", "FR", "HR", "HU", "IE", "IT", "LT", "LU", "LV", "MT", "NL", "PL", "PT", "RO", "SE", "SI", "SK"],
        StringComparer.Ordinal);

    /// <summary>
    /// The VAT identification number VIES is asked about (the two letters of the member state and the number), or null when VIES does not apply. The country comes from the number's prefix and,
    /// without one, from <paramref name="country"/>. A number with the prefix of a country that is no member state is not asked about.
    /// </summary>
    public static string? Vies(string? taxNumber, string? country)
    {
        if (Clean(taxNumber) is not { } number)
        {
            return null;
        }

        var prefix = number.Length > 2 && char.IsAsciiLetter(number[0]) && char.IsAsciiLetter(number[1]) ? number[..2] : null;
        if (prefix is not null && ViesCountry(prefix) is { } fromNumber)
        {
            return Sendable(fromNumber, number[2..]);
        }

        // The key of a French VAT number may be two letters, so such a number without its prefix is still French; elsewhere two leading letters name another country.
        return (prefix is null || country == "FR") && ViesCountry(country) is { } fromCompany ? Sendable(fromCompany, number) : null;
    }

    /// <summary>The Czech registration number (IČO) ARES is asked about, eight digits, or null when ARES does not apply.</summary>
    public static string? Ares(string? registrationNumber, string? country)
        => country == "CZ" && Clean(registrationNumber) is { Length: <= 8 } number && number.All(char.IsAsciiDigit) ? number.PadLeft(8, '0') : null;

    private static string? ViesCountry(string? code)
    {
        var vies = code == "GR" ? "EL" : code;
        return vies is not null && ViesCountries.Contains(vies) ? vies : null;
    }

    // The number goes into the path of the request: only ASCII letters and digits, and short enough for the column (ERD).
    private static string? Clean(string? value)
        => value is { Length: > 0 and <= 48 } && value.All(char.IsAsciiLetterOrDigit) ? value.ToUpperInvariant() : null;

    private static string? Sendable(string country, string number) => number.Length == 0 ? null : country + number;
}
