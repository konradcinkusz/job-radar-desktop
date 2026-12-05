namespace Kariera.AppHost;

/// <summary>Resource names of the developer AppHost.</summary>
public static class ResourceNames
{
    public const string Proxy = "kariera-proxy";
    public const string Host = "kariera-host";
    // TODO(orders): "kariera-orders" is added when src/Kariera.Orders exists on main.
}

/// <summary>Builds the Aspire model. Kept separate from Program so tests can build it without running it.</summary>
public static class KarieraAppModel
{
    public static void Build(IDistributedApplicationBuilder builder)
    {
        // Secrets are parameters (user-secrets or the dashboard prompt), never values in this file.
        var anthropicKey = builder.AddParameter("anthropic-api-key", secret: true);
        var hostToken = builder.AddParameter("host-access-token", secret: true);

        var proxy = builder.AddProject<Projects.Kariera_Proxy>(ResourceNames.Proxy)
            .WithHttpEndpoint(name: "http") // no launchSettings in the project: declare the endpoint
            .WithEnvironment("LICENSE_MODE", "mock")
            .WithEnvironment("ANTHROPIC_API_KEY", anthropicKey)
            .WithEnvironment("MODEL_CHEAP", "claude-haiku-5-5")
            .WithEnvironment("MODEL_STRONG", "claude-sonnet-5-5")
            .WithEnvironment("DB_PATH", Path.Combine(Path.GetTempPath(), "kariera-dev-proxy", "credits.db"))
            .WithHttpHealthCheck("/health")
            .WithExplicitStart();

        builder.AddProject<Projects.Kariera_Host>(ResourceNames.Host)
            .WithHttpEndpoint(name: "http")
            .WithEnvironment("Kariera__Mode", "Real")
            .WithEnvironment("Kariera__KeyProtector", "file")
            .WithEnvironment("Kariera__AccessToken", hostToken)
            .WithEnvironment("Kariera__DataDir", Path.Combine(Path.GetTempPath(), "kariera-dev-host"))
            .WithEnvironment("Kariera__Gateway__BaseUrl", proxy.GetEndpoint("http"))
            .WaitFor(proxy)
            .WithExplicitStart();
    }
}
