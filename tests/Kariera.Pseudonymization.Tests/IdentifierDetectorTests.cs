namespace Kariera.Pseudonymization.Tests;

public class IdentifierDetectorTests
{
    // All values are synthetic; the checksums were computed independently of the code under test.
    [Theory]
    [InlineData(IdentifierKind.Pesel, "50081200013")]
    [InlineData(IdentifierKind.Pesel, "02212300031")]
    [InlineData(IdentifierKind.Pesel, "50881200048")]
    [InlineData(IdentifierKind.Nip, "1234563218")]
    [InlineData(IdentifierKind.Nip, "123-456-32-18")]
    [InlineData(IdentifierKind.Nip, "123-45-63-218")]
    [InlineData(IdentifierKind.Regon, "123456785")]
    [InlineData(IdentifierKind.Regon, "12345678512347")]
    [InlineData(IdentifierKind.Krs, "KRS 0000123456")]
    [InlineData(IdentifierKind.Iban, "PL61 1090 1014 0000 0712 1981 2874")]
    [InlineData(IdentifierKind.Iban, "PL61109010140000071219812874")]
    [InlineData(IdentifierKind.Iban, "61 1090 1014 0000 0712 1981 2874")]
    [InlineData(IdentifierKind.Iban, "DE89 3704 0044 0532 0130 00")]
    [InlineData(IdentifierKind.LandRegister, "WA1M/00012345/1")]
    [InlineData(IdentifierKind.LandRegister, "KR1P/00099999/4")]
    [InlineData(IdentifierKind.IdCard, "ABC412345")]
    [InlineData(IdentifierKind.IdCard, "XYZ 100001")]
    [InlineData(IdentifierKind.Phone, "+48 601 234 567")]
    [InlineData(IdentifierKind.Phone, "601234567")]
    [InlineData(IdentifierKind.Phone, "22 123 45 67")]
    [InlineData(IdentifierKind.Email, "jan.testowy@example.com")]
    [InlineData(IdentifierKind.CaseNumber, "I C 123/21")]
    [InlineData(IdentifierKind.CaseNumber, "VIII GC 1234/19")]
    [InlineData(IdentifierKind.CaseNumber, "Ds. 12/21")]
    [InlineData(IdentifierKind.BailiffCase, "Km 456/22")]
    [InlineData(IdentifierKind.Plate, "WA 12345")]
    [InlineData(IdentifierKind.Plate, "KR 1AB23")]
    public void Finds_valid_value(IdentifierKind kind, string value)
    {
        var found = IdentifierDetector.Detect($"Dane: {value}, dalej.");
        found.ShouldContain(d => d.Kind == kind && d.Value == value, $"{kind} {value}: " + string.Join(";", found.Select(f => f.Kind + "=" + f.Value)));
    }

    [Theory]
    [InlineData(IdentifierKind.Pesel, "50081200014")]            // wrong check digit
    [InlineData(IdentifierKind.Pesel, "50131200011")]            // right check digit, month 13 is no date
    [InlineData(IdentifierKind.Nip, "1234563219")]               // wrong check digit
    [InlineData(IdentifierKind.Regon, "123456786")]              // REGON-9: wrong check digit (it may still read as a phone number: masking too much is safe)
    [InlineData(IdentifierKind.Regon, "12345678512348")]         // REGON-14: wrong check digit
    [InlineData(IdentifierKind.Iban, "PL62 1090 1014 0000 0712 1981 2874")] // mod 97 fails
    [InlineData(IdentifierKind.LandRegister, "WA1M/00012345/2")] // wrong control digit
    [InlineData(IdentifierKind.IdCard, "ABC512345")]             // wrong check digit
    public void Rejects_checksum_failure(IdentifierKind kind, string value) =>
        IdentifierDetector.Detect($"Dane: {value}, dalej.").ShouldNotContain(d => d.Kind == kind);

    [Fact]
    public void Bare_digits_are_found_only_with_a_valid_checksum_and_never_inside_longer_runs()
    {
        IdentifierDetector.Detect("12345632180").ShouldBeEmpty(); // a NIP followed by a digit is an 11-digit number that is no PESEL
        IdentifierDetector.Detect("Kwota 12 345 PLN i 2024-01-31.").ShouldBeEmpty(); // amounts and dates stay untouched
    }

    [Fact]
    public void Spans_do_not_overlap_and_the_earlier_rule_wins()
    {
        var text = "Pozew I Km 12/21 oraz KRS 0000123456 i konto PL61109010140000071219812874.";
        var found = IdentifierDetector.Detect(text);
        found.Select(d => d.Kind).ShouldBe([IdentifierKind.BailiffCase, IdentifierKind.Krs, IdentifierKind.Iban]);
        for (var i = 1; i < found.Count; i++) found[i].Start.ShouldBeGreaterThanOrEqualTo(found[i - 1].End);
        found.ShouldAllBe(d => text.Substring(d.Start, d.Length) == d.Value);
    }

    [Fact]
    public void An_iban_followed_by_an_uppercase_word_keeps_only_its_own_characters()
    {
        var d = IdentifierDetector.Detect("PL61 1090 1014 0000 0712 1981 2874 ZUS").ShouldHaveSingleItem();
        d.Value.ShouldBe("PL61 1090 1014 0000 0712 1981 2874");
    }

    [Fact]
    public void Detection_is_deterministic() =>
        IdentifierDetector.Detect("PESEL 50081200013, NIP 1234563218").ShouldBe(IdentifierDetector.Detect("PESEL 50081200013, NIP 1234563218"));

    [Fact]
    public void Pesel_birth_date_decodes_every_century()
    {
        Checksums.BirthDate("50081200013").ShouldBe(new DateOnly(1950, 8, 12));
        Checksums.BirthDate("02212300031").ShouldBe(new DateOnly(2002, 1, 23));
        Checksums.BirthDate("50881200048").ShouldBe(new DateOnly(1850, 8, 12));
        Checksums.BirthDate("50131200011").ShouldBeNull();
    }
}

public class PseudonymDetectorTests
{
    [Fact]
    public void Known_entities_win_over_patterns_and_names_and_match_whole_words_only()
    {
        var known = new[] { new KnownEntity(IdentifierKind.Person, "Jan Testowy"), new KnownEntity(IdentifierKind.Address, "ul. Próbna 5/7, Wrocław") };
        var found = new PseudonymDetector(known).Detect("Jan Testowy mieszka przy ul. Próbna 5/7, Wrocław; Janina Testowa nie.");
        found.Select(d => (d.Kind, d.Value)).ShouldBe([(IdentifierKind.Person, "Jan Testowy"), (IdentifierKind.Address, "ul. Próbna 5/7, Wrocław")]);
    }

    [Fact]
    public void Dictionary_first_names_are_found_capitalised_whole_words_only()
    {
        var found = new PseudonymDetector([]).Detect("Pisze Anna do Marka; anna i Annabela nie.");
        found.Select(d => d.Value).ShouldBe(["Anna"]);
        found.ShouldAllBe(d => d.Kind == IdentifierKind.FirstName);
    }

    [Fact]
    public void Dictionary_has_both_genders_and_no_duplicates()
    {
        var d = FirstNameDictionary.Default;
        d.Male.Count.ShouldBeGreaterThan(30);
        d.Female.Count.ShouldBeGreaterThan(30);
        d.Male.Intersect(d.Female).ShouldBeEmpty();
    }

    [Fact]
    public void Detections_and_entities_are_marked_sensitive()
    {
        typeof(Detection).IsDefined(typeof(Kariera.Contracts.SensitiveContentAttribute), true).ShouldBeTrue();
        typeof(KnownEntity).IsDefined(typeof(Kariera.Contracts.SensitiveContentAttribute), true).ShouldBeTrue();
    }
}
