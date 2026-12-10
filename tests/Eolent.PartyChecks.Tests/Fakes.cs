using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Eolent.PartyChecks.Tests;

/// <summary>A clock the test moves. Only the time of day is fake: timers stay real, so the waits of the HTTP client work.</summary>
public sealed class FakeClock : TimeProvider
{
    private TimeSpan _ahead;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _ahead;

    public void Advance(TimeSpan by) => _ahead += by;
}

/// <summary>
/// Stands where the network is: both registers answer from the files under <c>recorded</c>, by what the test says. A register the test says nothing about fails the connection, so no test can
/// reach a real one.
/// </summary>
public sealed class RecordedRegisters : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = new(StringComparer.Ordinal);

    /// <summary>The requested addresses, in order.</summary>
    public ConcurrentQueue<Uri> Requests { get; } = new();

    public void Vies(string file, HttpStatusCode status = HttpStatusCode.OK) => _answers["vies"] = Recorded("vies/" + file, status);

    public void Ares(string file, HttpStatusCode status = HttpStatusCode.OK) => _answers["ares"] = Recorded("ares/" + file, status);

    public void Answer(string register, Func<CancellationToken, Task<HttpResponseMessage>> answer) => _answers[register] = answer;

    public void Body(string register, string body, HttpStatusCode status = HttpStatusCode.OK) => _answers[register] = _ => Task.FromResult(Response(body, status));

    public int Calls(string register) => Requests.Count(r => Register(r) == register);

    public static HttpResponseMessage Response(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request.RequestUri!);
        return _answers.TryGetValue(Register(request.RequestUri!), out var answer)
            ? await answer(cancellationToken)
            : throw new HttpRequestException("No recorded answer.");
    }

    private static string Register(Uri uri) => uri.AbsolutePath.Contains("/vat/", StringComparison.Ordinal) ? "vies" : "ares";

    private static Func<CancellationToken, Task<HttpResponseMessage>> Recorded(string file, HttpStatusCode status)
    {
        var body = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "recorded", file));
        return _ => Task.FromResult(Response(body, status));
    }
}
