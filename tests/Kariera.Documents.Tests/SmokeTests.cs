using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

public class SmokeTests
{
    [Fact]
    public void Module_builds() => true.ShouldBeTrue();
}
