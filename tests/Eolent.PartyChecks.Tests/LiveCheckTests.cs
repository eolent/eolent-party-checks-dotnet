using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Eolent.PartyChecks.Application;
using Eolent.PartyChecks.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace Eolent.PartyChecks.Tests;

/// <summary>
/// A check a maintainer runs by hand against the real registers, never in CI: it does nothing unless <c>EOLENT_LIVE_VIES</c> (a VAT number with its country) or <c>EOLENT_LIVE_ARES</c> (an IČO)
/// is set. Read the terms of the register before you set one (<c>docs/releasing.md</c>).
/// </summary>
[Trait("Category", "Live")]
public sealed class LiveCheckTests
{
    [Fact]
    public Task VIES_still_answers_as_documented()
        => AskAsync("EOLENT_LIVE_VIES", "https://ec.europa.eu/taxation_customs/vies/rest-api/", http => new ViesRegister(http, NullLogger<ViesRegister>.Instance));

    [Fact]
    public Task ARES_still_answers_as_documented()
        => AskAsync("EOLENT_LIVE_ARES", "https://ares.gov.cz/ekonomicke-subjekty-v-be/rest/", http => new AresRegister(http, NullLogger<AresRegister>.Instance));

    private static async Task AskAsync(string variable, string address, Func<HttpClient, IPartyCheckProvider> register)
    {
        if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } number)
        {
            return;
        }

        using var http = new HttpClient { BaseAddress = new Uri(address) };
        var answer = await register(http).CheckAsync(number, CancellationToken.None);
        Assert.True(answer.Result != "unavailable", answer.Error);
    }
}
