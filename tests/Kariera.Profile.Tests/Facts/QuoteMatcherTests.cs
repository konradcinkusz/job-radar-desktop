using Kariera.Profile.Facts;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Facts;

public class QuoteMatcherTests
{
    private const string Cv = "Starszy księgowy,\n  Firma  Przykładowa Sp. z o.o. – 2019–2023\nZnajomość języka angielskiego (B2)";

    [Theory]
    [InlineData("Starszy księgowy")]
    [InlineData("STARSZY KSIEGOWY")]
    [InlineData("starszy ksiegowy, firma przykladowa sp. z o.o.")]
    [InlineData("Firma Przykładowa Sp. z o.o. - 2019-2023")]
    [InlineData("Znajomość języka angielskiego (B2)")]
    public void Tolerant_matches(string quote) => QuoteMatcher.Occurs(Cv, quote).ShouldBeTrue();

    [Theory]
    [InlineData("Dyrektor finansowy")]
    [InlineData("Starszy księgowy w Firmie Przykładowej")]   // altered wording
    [InlineData("księgowy starszy")]                         // reordered words
    [InlineData("Znajomość języka niemieckiego (C1)")]
    [InlineData("ab")]                                       // too short
    [InlineData("")]
    [InlineData("   ")]
    public void Rejected(string quote) => QuoteMatcher.Occurs(Cv, quote).ShouldBeFalse();

    [Fact]
    public void Returns_the_exact_source_span()
    {
        QuoteMatcher.FindVerbatim(Cv, "firma przykladowa sp. z o.o.").ShouldBe("Firma  Przykładowa Sp. z o.o.");
        QuoteMatcher.FindVerbatim(Cv, "KSIEGOWY").ShouldBe("księgowy");
    }

    [Fact]
    public void Polish_letters_fold_including_l_stroke() =>
        QuoteMatcher.Occurs("Łódź, Gdańsk", "lodz, gdansk").ShouldBeTrue();
}
