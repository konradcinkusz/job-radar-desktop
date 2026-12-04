using Shouldly;
using Xunit;

namespace Kariera.Storage.Tests;

public class SmokeTests
{
    [Fact]
    public void Module_builds() => true.ShouldBeTrue();
}
