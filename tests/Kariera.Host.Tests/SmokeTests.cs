using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Host.Tests;

public class SmokeTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Health_is_ok() => (await factory.CreateClient().GetAsync("/api/health")).IsSuccessStatusCode.ShouldBeTrue();
}
