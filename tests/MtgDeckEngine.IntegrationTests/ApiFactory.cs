using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Graph.Repositories;
using VDS.RDF;

namespace MtgDeckEngine.IntegrationTests;

/// <summary>
/// The API's own pipeline, in process, over an in-memory graph.
///
/// The controllers are thin — they validate input and delegate — so the part
/// worth testing is not their bodies but everything around them: that a URL
/// routes, that a query string binds to the parameter it claims to, that a bad
/// request comes back 400 rather than 500, that an export is served as
/// <c>text/plain</c>, and that an enum serialises by name. None of that is
/// reachable from a unit test holding a controller instance, because none of it
/// is in the controller.
///
/// That is rule 04's "test the rule and the transition, not the plumbing" read
/// from the other side: the plumbing is exactly what a controller is, so the
/// only honest test of one goes through the pipe.
///
/// <para>
/// Three substitutions, each for a reason:
/// <list type="bullet">
/// <item><see cref="IGraphRepository"/> becomes in-memory, so tests need no
/// Fuseki and can seed exactly the triples a case needs.</item>
/// <item><see cref="IBracketService"/> becomes <see cref="LocalBracketService"/>,
/// the offline estimator — the real one calls Commander Spellbook, and a
/// controller test that depends on a third party's uptime is intermittence
/// contracted.</item>
/// <item>Every <see cref="IHostedService"/> is removed. The API starts an
/// ingestion worker, and a test run must not begin by downloading Scryfall.</item>
/// </list>
/// </para>
///
/// <para>
/// <b>Not</b> substituted: <c>ScryfallBulkCache</c>. It loads 39,000 cards from
/// a local file on first use, so the endpoints that need it are tested only up
/// to their validation boundary — which is honest about what a controller test
/// can show, rather than pretending a 624 MB dependency is a unit.
/// </para>
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>The store the API reads, exposed so tests can seed it.</summary>
    public InMemoryGraphRepository Graph { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IGraphRepository>();
            services.AddSingleton<IGraphRepository>(Graph);

            services.RemoveAll<IBracketService>();
            services.AddSingleton<IBracketService>(new LocalBracketService());

            foreach (var hosted in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
                services.Remove(hosted);
        });
    }

    /// <summary>Load Turtle into the store the API will read.</summary>
    public Task SeedAsync(string turtle, Uri? namedGraph = null)
        => Graph.LoadTurtleAsync(turtle, namedGraph, default);
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
