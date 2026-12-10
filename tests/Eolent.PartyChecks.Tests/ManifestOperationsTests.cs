using System;
using System.IO;
using System.Linq;
using Eolent.Architecture;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Modules;
using Eolent.Parties.Api;
using Eolent.PartyChecks.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Eolent.PartyChecks.Tests;

/// <summary>The manifest <c>operations</c> of the module are generated from its endpoints, never hand-written.</summary>
public sealed class ManifestOperationsTests
{
    private static readonly string[] Expected = ["partyChecksCompaniesCheck", "partyChecksCompaniesGet", "partyChecksList"];

    [Fact]
    public void The_manifest_lists_exactly_the_operations_the_endpoints_declare()
    {
        var manifest = Path.Combine(ProjectGraph.FindRoot("Eolent.PartyChecks.sln"), "src", "Eolent.PartyChecks", "Eolent.PartyChecks.Api", "module.json");
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddEolent(b =>
        {
            b.AddModule(new PartiesModule());
            b.AddModule(new PartyChecksModule());
        });
        builder.Services.AddEolentListQueries();
        using var app = builder.Build();
        // Parties is mapped too, so that the check covers both manifests and no problem has to be left out.
        app.MapEolentParties();
        app.MapEolentPartyChecks();
        var operations = OpenApiDocument.Operations(((IEndpointRouteBuilder)app).DataSources);

        // Run once with EOLENT_UPDATE_MANIFESTS=1 to rewrite module.json from the code.
        if (Environment.GetEnvironmentVariable("EOLENT_UPDATE_MANIFESTS") == "1" && ManifestOperations.Update(manifest, operations, PartyChecksEndpoints.Module))
        {
            Assert.Fail("module.json was rewritten from the code. Build and run the tests again to check it.");
        }

        var catalog = app.Services.GetRequiredService<IModuleCatalog>();
        var problems = ManifestOperations.Check(operations, catalog);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.Equal(Expected, operations.Select(static o => o.OperationId).Where(static id => id.StartsWith("partyChecks", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }
}
