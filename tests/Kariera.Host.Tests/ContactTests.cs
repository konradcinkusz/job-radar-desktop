using Kariera.Gateway.Client;
using Kariera.Host.Real;
using Kariera.Host.Services;
using Kariera.Pseudonymization;
using Shouldly;
using Xunit;

namespace Kariera.Host.Tests;

/// <summary>Contact profile: validation, normalisation and what the pseudonymiser is told to mask.</summary>
public sealed class ContactTests
{
    private static ContactProfile Valid() => new("Zofia Przykładowska", "zofia@example.com", "+48 602 111 222", "Gdynia", ["https://example.com/zofia"]);

    [Fact]
    public void A_valid_profile_is_accepted_and_normalised()
    {
        var p = ContactValidator.Validate(new ContactProfile("  Zofia   Przykładowska ", " zofia@example.com ", "602-111-222", " Gdynia ", ["  example.com/zofia ", "EXAMPLE.com/zofia", " "]));
        p.FullName.ShouldBe("Zofia Przykładowska");
        p.Email.ShouldBe("zofia@example.com");
        p.Phone.ShouldBe("602-111-222");
        p.City.ShouldBe("Gdynia");
        p.Links.ShouldBe(["https://example.com/zofia"]);
    }

    [Fact]
    public void Only_the_name_is_required()
    {
        var p = ContactValidator.Validate(new ContactProfile("Jan Nowak-Kowalski", "", " ", null, null));
        (p.Email, p.Phone, p.City).ShouldBe((null, null, null));
        p.LinkList.ShouldBeEmpty();
    }

    public static TheoryData<string, string> Invalid => new()
    {
        { "", ErrorCodes.NameInvalid }, { "Jan", ErrorCodes.NameInvalid }, { "Jan 4owak", ErrorCodes.NameInvalid }, { new string('a', 40) + " " + new string('b', 41), ErrorCodes.NameInvalid },
    };

    [Theory, MemberData(nameof(Invalid))]
    public void A_bad_name_is_refused(string name, string code) => Fail(Valid() with { FullName = name }, code);

    [Theory]
    [InlineData("nie-email"), InlineData("a@b"), InlineData("a b@example.com"), InlineData("@example.com")]
    public void A_bad_email_is_refused(string email) => Fail(Valid() with { Email = email }, ErrorCodes.EmailInvalid);

    [Fact]
    public void A_too_long_email_is_refused() => Fail(Valid() with { Email = new string('a', 115) + "@example.com" }, ErrorCodes.EmailInvalid);

    [Theory]
    [InlineData("12345"), InlineData("abc 602 111 222"), InlineData("602 111 222 333 444 555"), InlineData("602+111+222"), InlineData("6021112223334445556")]
    public void A_bad_phone_is_refused(string phone) => Fail(Valid() with { Phone = phone }, ErrorCodes.PhoneInvalid);

    [Theory]
    [InlineData("Gdynia 123"), InlineData("<b>")]
    public void A_bad_city_is_refused(string city) => Fail(Valid() with { City = city }, ErrorCodes.CityInvalid);

    [Fact]
    public void A_too_long_city_is_refused() => Fail(Valid() with { City = new string('a', 61) }, ErrorCodes.CityInvalid);

    [Theory]
    [InlineData("javascript:alert(1)"), InlineData("ftp://example.com"), InlineData("https://user:pw@example.com"), InlineData("http://")]
    public void A_bad_link_is_refused(string link) => Fail(Valid() with { Links = [link] }, ErrorCodes.LinkInvalid);

    [Fact]
    public void Too_many_or_too_long_links_are_refused()
    {
        Fail(Valid() with { Links = Enumerable.Range(0, 6).Select(i => $"https://example.com/{i}").ToList() }, ErrorCodes.TooManyLinks);
        Fail(Valid() with { Links = ["https://example.com/" + new string('a', 200)] }, ErrorCodes.LinkInvalid);
    }

    [Fact]
    public void A_null_body_is_a_name_error() => Should.Throw<ApiException>(() => ContactValidator.Validate(null)).Code.ShouldBe(ErrorCodes.NameInvalid);

    private static void Fail(ContactProfile p, string code) => Should.Throw<ApiException>(() => ContactValidator.Validate(p)).Code.ShouldBe(code);

    // ---- what the pseudonymiser masks -------------------------------------------------------------------------------------------

    [Fact]
    public void Every_contact_value_is_masked_wherever_it_appears_and_restored_locally()
    {
        var text = "Zofia Przykładowska, tel. 602 111 222 (też +48602111222), zofia@example.com, mieszkam w Gdynia, https://example.com/zofia oraz example.com/zofia. Pani Przykładowska pracuje.";
        var (masked, session) = new Pseudonymizing(7).Mask(text, ContactEntities.From(Valid()));
        foreach (var secret in new[] { "Zofia", "Przykładowska", "602 111 222", "602111222", "zofia@example.com", "Gdynia", "example.com/zofia" })
            masked.ShouldNotContain(secret, Case.Insensitive);
        session.Restore(masked).ShouldBe(text);
    }

    [Fact]
    public void A_middle_name_is_masked_too()
    {
        var (masked, session) = new Pseudonymizing(7).Mask("Anna Maria Wiśniewska szuka pracy.", ContactEntities.From(new ContactProfile("Anna Maria Wiśniewska")));
        masked.ShouldNotContain("Maria");
        masked.ShouldNotContain("Wiśniewska");
        session.Restore(masked).ShouldBe("Anna Maria Wiśniewska szuka pracy.");
    }

    [Fact]
    public void No_profile_means_nothing_extra_is_masked() => ContactEntities.From(null).ShouldBeSameAs(PseudonymContext.Empty);
}
