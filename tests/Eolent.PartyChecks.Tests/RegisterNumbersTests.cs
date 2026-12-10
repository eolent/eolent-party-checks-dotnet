using Eolent.PartyChecks.Domain;

namespace Eolent.PartyChecks.Tests;

/// <summary>Which register applies to a country and number (PRD W2).</summary>
public sealed class RegisterNumbersTests
{
    [Theory]
    [Trait("requirement", "W2")]
    [InlineData("CZ12345678", "CZ", "CZ12345678")]
    [InlineData("12345678", "CZ", "CZ12345678")]
    [InlineData("SK1234567890", "CZ", "SK1234567890")] // The prefix of the number wins over the country of the company.
    [InlineData("EL123456789", "GR", "EL123456789")]
    [InlineData("GR123456789", null, "EL123456789")] // VIES writes Greece as EL, not as the ISO code.
    [InlineData("123456789", "GR", "EL123456789")]
    [InlineData("ATU12345678", null, "ATU12345678")]
    [InlineData("U12345678", "AT", "ATU12345678")]
    [InlineData("AB123456789", "FR", "FRAB123456789")] // A French key of two letters is not a prefix.
    [InlineData("GB123456789", "CZ", null)]
    [InlineData("123456789", "US", null)]
    [InlineData("123456789", null, null)]
    [InlineData("CZ12/345", "CZ", null)]
    [InlineData(null, "CZ", null)]
    public void Vies_applies_to_a_number_of_a_member_state(string? taxNumber, string? country, string? sent) => Assert.Equal(sent, RegisterNumbers.Vies(taxNumber, country));

    [Theory]
    [Trait("requirement", "W2")]
    [InlineData("12345678", "CZ", "12345678")]
    [InlineData("25596", "CZ", "00025596")]
    [InlineData("123456789", "CZ", null)]
    [InlineData("12A45678", "CZ", null)]
    [InlineData("12345678", "SK", null)]
    [InlineData(null, "CZ", null)]
    public void Ares_applies_to_a_Czech_registration_number(string? number, string? country, string? sent) => Assert.Equal(sent, RegisterNumbers.Ares(number, country));
}
