using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Graph;
using MtgDeckEngine.Graph.Repositories;
using VDS.RDF;
using Xunit;

namespace MtgDeckEngine.IntegrationTests;

/// <summary>
/// A real Fuseki, in a container, for the tests that cannot be written any other
/// way.
///
/// The unit suite runs against dotNetRDF's in-memory Leviathan engine, which
/// evaluates SPARQL correctly and therefore cannot reproduce the two worst bugs
/// this project has had — both of which were Jena behaviours, not SPARQL
/// semantics:
///
/// <list type="bullet">
/// <item>A non-canonical <c>xsd:decimal</c> is accepted on INSERT, returned
/// canonical on SELECT, and then will not match a DELETE. Delete-before-insert
/// silently no-ops and every re-ingest adds another price triple.</item>
/// <item>Fuseki posts SPARQL Update as an HTTP form and Jetty rejects bodies
/// over 20 MB, reaching the client as a bare 500 with no hint of the
/// cause.</item>
/// </list>
///
/// <see cref="SavedDeckServiceTests"/> in the unit suite says as much in a
/// comment: its cross-multiplication regression "passed against the broken form
/// too, so catching it needs a Fuseki-backed integration test". This is that.
///
/// <para>
/// The image is <b>built from the repository's own <c>docker/fuseki</c></b>
/// rather than pulled from Docker Hub. Testing against a different Fuseki build
/// would be testing a different store than production runs, and these bugs are
/// specific to the Jena version. It is a TDB2 dataset for the same reason: the
/// decimal bug lives in the storage layer, and an in-memory dataset is not the
/// thing that broke.
/// </para>
/// </summary>
public sealed class FusekiFixture : IAsyncLifetime
{
    private const string ImageTag = "mtg/fuseki:integration-tests";
    private const ushort FusekiPort = 3030;

    private IFutureDockerImage? _image;
    private IContainer? _container;
    private HttpClient? _http;

    /// <summary>Why the fixture could not start, or null when it did.</summary>
    public string? SkipReason { get; private set; }

    public string BaseAddress =>
        $"http://{_container!.Hostname}:{_container.GetMappedPublicPort(FusekiPort)}";

    public async Task InitializeAsync()
    {
        try
        {
            // Relative to the test assembly's output directory, which is
            // bin/Debug/net10.0 under the project — hence four levels up.
            var repoRoot = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

            _image = new ImageFromDockerfileBuilder()
                .WithDockerfileDirectory(Path.Combine(repoRoot, "docker", "fuseki"))
                .WithDockerfile("Dockerfile")
                .WithName(ImageTag)
                .WithCleanUp(false)       // keep it cached between runs; it is pinned
                .Build();

            await _image.CreateAsync().ConfigureAwait(false);

            _container = new ContainerBuilder(_image)
                .WithPortBinding(FusekiPort, true)
                .WithEnvironment("JVM_ARGS", "-Xmx1g")
                .WithWaitStrategy(Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(r => r
                        .ForPath("/$/ping")
                        .ForPort(FusekiPort)))
                .Build();

            await _container.StartAsync().ConfigureAwait(false);
            _http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        }
        catch (Exception ex)
        {
            // A machine with no Docker is BLOCKED, not FAIL: the tests say so
            // and skip rather than reporting a defect that was never measured.
            SkipReason = $"Could not start Fuseki in Docker: {ex.Message}";
        }
    }

    public async Task DisposeAsync()
    {
        _http?.Dispose();
        if (_container is not null) await _container.DisposeAsync().ConfigureAwait(false);
        if (_image is not null) await _image.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A repository pointed at the container, as the API would build it.</summary>
    public FusekiGraphRepository NewRepository() => new(
        _http!,
        Microsoft.Extensions.Options.Options.Create(new FusekiOptions
        {
            QueryEndpoint = $"{BaseAddress}/mtg/sparql",
            UpdateEndpoint = $"{BaseAddress}/mtg/update",
        }),
        NullLogger<FusekiGraphRepository>.Instance);

    private int _subjects;

    /// <summary>
    /// A subject URI no other test uses.
    ///
    /// This is how the tests isolate, rather than clearing the store between
    /// them. Twelve <c>DROP ALL</c>s against one TDB2 dataset produced results
    /// that did not reproduce when the same test ran alone, and chasing that is
    /// not what these tests are for. A unique subject cannot be interfered with,
    /// and it lets the suite run in any order.
    /// </summary>
    public string NewSubject([System.Runtime.CompilerServices.CallerMemberName] string caller = "")
        => $"http://example.org/mtg#test/{caller}/{Interlocked.Increment(ref _subjects)}";

    /// <summary>
    /// Empty the store. Only for the tests that must count a whole named graph;
    /// anything that can scope to <see cref="NewSubject"/> should.
    /// </summary>
    public Task ClearAsync(CancellationToken ct = default)
        => NewRepository().UpdateAsync("DROP ALL", ct);

    /// <summary>Raw SPARQL, for asserting on what the store really holds.</summary>
    public async Task<IReadOnlyList<string?>> SelectAsync(
        string sparql, string variable, CancellationToken ct = default)
    {
        var rows = await NewRepository().QueryAsync(sparql, ct).ConfigureAwait(false);
        return rows.Select(r => (r[variable] as ILiteralNode)?.Value
                             ?? r[variable]?.ToString())
                   .ToList();
    }

    public async Task<int> CountAsync(string pattern, CancellationToken ct = default)
    {
        var rows = await NewRepository()
            .QueryAsync($"SELECT (COUNT(*) AS ?n) WHERE {{ {pattern} }}", ct)
            .ConfigureAwait(false);
        return int.Parse((rows.Single()["n"] as ILiteralNode)!.Value);
    }
}

/// <summary>
/// One container for the whole assembly. Starting Fuseki costs seconds and the
/// tests clean up after themselves, so per-test containers would buy isolation
/// the <see cref="FusekiFixture.ClearAsync"/> call already provides.
/// </summary>
[CollectionDefinition(Name)]
public sealed class FusekiCollection : ICollectionFixture<FusekiFixture>
{
    public const string Name = "fuseki";
}
