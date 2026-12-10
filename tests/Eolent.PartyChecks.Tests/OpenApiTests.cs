using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Eolent.Architecture;

namespace Eolent.PartyChecks.Tests;

/// <summary>
/// The OpenAPI description of the module, kept as the golden file <c>openapi/party-checks.v1.json</c>: a change of the HTTP contract shows in the diff, and eolent-party-checks-react generates its
/// types from the file of the matching release. It is the kernel's description of a host with Parties and this module, cut to the operations of this module and the schemas they use.
/// Run the tests with <c>EOLENT_UPDATE_OPENAPI=1</c> to rewrite the file; such a run fails on purpose.
/// </summary>
public sealed class OpenApiTests
{
    private static readonly string Golden = Path.Combine(ProjectGraph.FindRoot("Eolent.PartyChecks.sln"), "openapi", "party-checks.v1.json");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public async Task The_description_equals_the_golden_file()
    {
        await using var host = new PartyChecksHost();
        var response = await host.Client(PartyChecksHost.Admin).GetAsync(new Uri("/openapi/v1.json", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var current = Cut(JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject()).ToJsonString(Indented).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";

        if (Environment.GetEnvironmentVariable("EOLENT_UPDATE_OPENAPI") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Golden)!);
            await File.WriteAllTextAsync(Golden, current);
            Assert.Fail($"{Golden} was rewritten; run the tests again without EOLENT_UPDATE_OPENAPI to check it, and commit the file.");
        }

        Assert.True(File.Exists(Golden), $"{Golden} is missing; run the tests with EOLENT_UPDATE_OPENAPI=1 to write it.");
        var golden = (await File.ReadAllTextAsync(Golden)).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.True(golden == current, "The OpenAPI description of the module differs from openapi/party-checks.v1.json. Run the tests with EOLENT_UPDATE_OPENAPI=1, check the diff, and commit the file.");
    }

    private static JsonObject Cut(JsonObject document)
    {
        var paths = document["paths"]!.AsObject();
        foreach (var path in paths.Select(static p => p.Key).Where(static p => !p.Contains("party-checks", StringComparison.Ordinal)).ToList())
        {
            paths.Remove(path);
        }

        // Keep the components the remaining paths reach, directly or through another component.
        var components = document["components"]!.AsObject();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<JsonNode>([paths]);
        while (queue.TryDequeue(out var node))
        {
            if (node is JsonObject map)
            {
                if (map["$ref"] is JsonValue reference && used.Add(reference.GetValue<string>()) && reference.GetValue<string>().Split('/') is ["#", "components", var kind, var name])
                {
                    queue.Enqueue(components[kind]![name]!);
                }

                foreach (var child in map.Select(static p => p.Value).OfType<JsonNode>())
                {
                    queue.Enqueue(child);
                }
            }
            else if (node is JsonArray array)
            {
                foreach (var child in array.OfType<JsonNode>())
                {
                    queue.Enqueue(child);
                }
            }
        }

        foreach (var (kind, values) in components.Where(static c => c.Key != "securitySchemes").ToList())
        {
            foreach (var name in values!.AsObject().Select(static v => v.Key).Where(n => !used.Contains($"#/components/{kind}/{n}")).ToList())
            {
                values.AsObject().Remove(name);
            }
        }

        document.Remove("tags");
        return document;
    }
}
