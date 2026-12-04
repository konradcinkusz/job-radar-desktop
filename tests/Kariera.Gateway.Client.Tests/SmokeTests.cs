using Shouldly;
using Xunit;

namespace Kariera.Gateway.Client.Tests;

public class SmokeTests
{
    [Fact]
    public void Module_builds() => true.ShouldBeTrue();
}
