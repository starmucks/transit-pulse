using Testcontainers.Redpanda;

namespace TransitPulse.Integration.Tests.Kafka;

/// <summary>One Redpanda broker in Docker per test class; tests isolate themselves by topic name.</summary>
public sealed class RedpandaFixture : IAsyncLifetime
{
    // The version the AppHost runs, so tests exercise the broker the system uses.
    // mirror.gcr.io: Docker Hub pull-through so CI avoids Hub 429 on shared GHA IPs.
    private readonly RedpandaContainer _container = new RedpandaBuilder("mirror.gcr.io/redpandadata/redpanda:v26.2.4").Build();

    /// <summary><c>host:port</c> of the broker's Kafka listener.</summary>
    public string BootstrapServers { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        // The module reports a URI such as "PLAINTEXT://127.0.0.1:32768/"; clients are given host:port.
        var address = _container.GetBootstrapAddress();
        BootstrapServers = address.Contains("://", StringComparison.Ordinal) ? new Uri(address).Authority : address;
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
