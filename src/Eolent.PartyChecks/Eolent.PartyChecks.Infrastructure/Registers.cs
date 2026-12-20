using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Outgoing;
using Eolent.PartyChecks.Application;
using Eolent.PartyChecks.Domain;
using Microsoft.Extensions.Logging;

namespace Eolent.PartyChecks.Infrastructure;

/// <summary>What the two registers share: one GET, and every way of not answering turned into <c>unavailable</c> (PRD N1, N3).</summary>
public abstract partial class RegisterClient : IPartyCheckProvider
{
    private static readonly Action<ILogger, string, string, Exception?> LogUnavailable =
        LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(1, "RegisterUnavailable"), "The register {Provider} gave no answer: {Failure}");

    private readonly HttpClient _http;
    private readonly ILogger _logger;

    /// <summary>Creates the client over the typed <see cref="HttpClient"/> of the kernel's outgoing call convention.</summary>
    protected RegisterClient(HttpClient http, ILogger logger)
    {
        _http = http;
        _logger = logger;
    }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <summary>The path of the question, relative to the base address.</summary>
    protected abstract string Path(string number);

    /// <summary>The answer in a <c>200</c> body, or null when the body is not what the register documents.</summary>
    protected abstract RegisterAnswer? Read(JsonElement body);

    /// <summary>What a status that is not a success means; by default the register could not answer.</summary>
    protected virtual RegisterAnswer Refused(HttpStatusCode status)
        => Unavailable(status == HttpStatusCode.TooManyRequests ? "rate limited" : FormattableString.Invariant($"http {(int)status}"));

    /// <inheritdoc />
    public async Task<RegisterAnswer> CheckAsync(string number, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(new Uri(Path(number), UriKind.Relative), cancellationToken).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                return Refused(response.StatusCode);
            }

            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return body.RootElement.ValueKind == JsonValueKind.Object && Read(body.RootElement) is { } answer ? answer : Unavailable("malformed answer");
        }
        catch (JsonException)
        {
            return Unavailable("malformed answer");
        }
#pragma warning disable CA1031 // N1: whatever the call throws (timeout, connection, open circuit, a bad base address) is a result, never a failure of the caller.
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            // A kernel client throws OutgoingCallException (0.2.0-alpha.12): what went wrong with the call is its inner exception.
            var cause = exception is OutgoingCallException { InnerException: { } inner } ? inner : exception;
            var failure = cause.GetType().Name;
            LogUnavailable(_logger, Name, failure, null);
            return Unavailable(failure.Contains("Timeout", StringComparison.Ordinal) || cause is OperationCanceledException ? "timeout" : "no answer");
        }
    }

    /// <summary>An <c>unavailable</c> answer.</summary>
    protected static RegisterAnswer Unavailable(string reason) => new(CheckResults.Unavailable, Error: reason);

    /// <summary>A text property of the body, trimmed, with its line breaks made spaces; null when missing, empty or the <c>---</c> that VIES gives for what it does not disclose.</summary>
    protected static string? Text(JsonElement body, string property)
        => body.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && LineBreaks().Replace(value.GetString()!, ", ").Trim().Trim(',').Trim() is { Length: > 0 } text && text != "---"
            ? text
            : null;

    [GeneratedRegex(@"\s*[\r\n]+\s*", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LineBreaks();

}

/// <summary>The EU VAT number check, <c>GET ms/{country}/vat/{number}</c>.</summary>
public sealed partial class ViesRegister(HttpClient http, ILogger<ViesRegister> logger) : RegisterClient(http, logger)
{
    /// <summary>The name of the client in logs and metrics.</summary>
    public const string ClientName = "PartyChecks.Vies";

    /// <inheritdoc />
    public override string Name => CheckProviders.Vies;

    /// <inheritdoc />
    protected override string Path(string number)
    {
        ArgumentNullException.ThrowIfNull(number);
        return $"ms/{Uri.EscapeDataString(number[..2])}/vat/{Uri.EscapeDataString(number[2..])}";
    }

    /// <inheritdoc />
    protected override RegisterAnswer? Read(JsonElement body)
    {
        if (!body.TryGetProperty("isValid", out var isValid) || isValid.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return null;
        }

        if (isValid.GetBoolean())
        {
            return new RegisterAnswer(CheckResults.Valid, Text(body, "name"), Text(body, "address"));
        }

        // Only an answer that rejects the number, or the input itself, is "invalid"; every other userError (MS_UNAVAILABLE, a limit, a timeout) may be different a moment later.
        var error = Text(body, "userError");
        return error is "INVALID" or "INVALID_INPUT"
            ? new RegisterAnswer(CheckResults.Invalid)
            : Unavailable(error is not null && Code().IsMatch(error) && error != "VALID" ? error : "malformed answer");
    }

    [GeneratedRegex("^[A-Z_]{1,60}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Code();
}

/// <summary>The Czech business register, <c>GET ekonomicke-subjekty/{ico}</c>.</summary>
public sealed class AresRegister(HttpClient http, ILogger<AresRegister> logger) : RegisterClient(http, logger)
{
    /// <summary>The name of the client in logs and metrics.</summary>
    public const string ClientName = "PartyChecks.Ares";

    /// <inheritdoc />
    public override string Name => CheckProviders.Ares;

    /// <inheritdoc />
    protected override string Path(string number) => "ekonomicke-subjekty/" + Uri.EscapeDataString(number);

    /// <inheritdoc />
    protected override RegisterAnswer Refused(HttpStatusCode status)
        // An unknown number is 404 and a number ARES rejects is 400: both are what the register answers (N3).
        => status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest ? new RegisterAnswer(CheckResults.Invalid) : base.Refused(status);

    /// <inheritdoc />
    protected override RegisterAnswer? Read(JsonElement body)
    {
        if (Text(body, "ico") is null || Text(body, "obchodniJmeno") is not { } name)
        {
            return null;
        }

        var address = body.TryGetProperty("sidlo", out var seat) && seat.ValueKind == JsonValueKind.Object ? Text(seat, "textovaAdresa") : null;
        return new RegisterAnswer(CheckResults.Valid, name, address);
    }
}
