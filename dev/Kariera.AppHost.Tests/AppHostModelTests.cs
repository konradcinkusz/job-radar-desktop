using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Kariera.AppHost;
using Shouldly;
using Xunit;

namespace Kariera.AppHost.Tests;

/// <summary>
/// Inspects the application model only. It is built with the plain <see cref="DistributedApplication.CreateBuilder(string[])"/>
/// and never started: no container runtime, no DCP and no network are needed. Limit: this proves the model, not that the
/// projects start (that needs the Aspire orchestrator and is a manual step, see docs/RUNNING.md).
/// </summary>
public class AppHostModelTests
{
    private static IReadOnlyList<IResource> Model()
    {
        var builder = DistributedApplication.CreateBuilder(["--Parameters:anthropic-api-key=x", "--Parameters:host-access-token=0123456789abcdef"]);
        KarieraAppModel.Build(builder);
        return builder.Resources.ToList();
    }

    [Fact]
    public void Model_lists_the_server_side_resources()
    {
        var names = Model().OfType<ProjectResource>().Select(r => r.Name);
        names.ShouldBe([ResourceNames.Proxy, ResourceNames.Host], ignoreOrder: true);
    }

    [Fact]
    public void Every_project_resource_is_explicit_start()
    {
        foreach (var r in Model().OfType<ProjectResource>())
            r.Annotations.OfType<ExplicitStartupAnnotation>().ShouldNotBeEmpty($"{r.Name} must not start by default");
    }

    [Fact]
    public void Desktop_shell_is_not_a_resource()
    {
        Model().Select(r => r.Name).ShouldNotContain(n => n.Contains("shell", StringComparison.OrdinalIgnoreCase));
    }
}
