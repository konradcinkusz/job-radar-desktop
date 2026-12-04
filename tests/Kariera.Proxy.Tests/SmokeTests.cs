using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Proxy.Tests;

public class SmokeTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Health_is_ok()
    {
        var res = await factory.CreateClient().GetAsync("/health");
        res.IsSuccessStatusCode.ShouldBeTrue();
    }
}
