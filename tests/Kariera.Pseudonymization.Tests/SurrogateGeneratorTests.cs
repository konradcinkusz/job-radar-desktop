using Kariera.Contracts;

namespace Kariera.Pseudonymization.Tests;

public class SurrogateGeneratorTests
{
    private const string Text =
        "Jan Kowalski złożył pozew przeciwko Annie Kowalskiej. Marek Nowak (PESEL 50081200013, NIP 1234563218, " +
        "konto PL61 1090 1014 0000 0712 1981 2874, e-mail jan.testowy@example.com) i Maria Nowak, zam. ul. Próbna 5. " +
        "Marka Nowaka i Markowi Nowakowi doręczono pismo; Kowalskiego pominięto. Kwota 12 345,67 zł, dnia 2024-01-31, Sąd Rejonowy w Łodzi.";

    private static readonly PersonEntity[] Persons =
    [
        new("Jan", "Kowalski", Gender.Male), new("Anna", "Kowalska", Gender.Female),
        new("Marek", "Nowak", Gender.Male), new("Maria", "Nowak", Gender.Female),
    ];

    private static Mapping Build(int seed, ReservedRanges? ranges = null)
    {
        var g = new SurrogateGenerator(seed, SurrogateGenerator.Words(Text), ranges);
        return g.Build(Persons, IdentifierDetector.Detect(Text));
    }

    [Fact]
    public void Round_trip_restores_the_text_with_every_inflected_form_for_many_seeds()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var map = Build(seed);
            var hidden = map.Pseudonymize(Text);
            hidden.ShouldNotBe(Text);
            map.Restore(hidden).ShouldBe(Text, $"seed {seed}");
        }
    }

    [Fact]
    public void No_original_survives_and_no_substitute_equals_an_original()
    {
        for (var seed = 0; seed < 150; seed++)
        {
            var map = Build(seed);
            var words = SurrogateGenerator.Words(map.Pseudonymize(Text)).ToHashSet();
            foreach (var e in map.Entries)
            {
                e.Substitute.ShouldNotBe(e.Original);
                map.Entries.Select(x => x.Original).ShouldNotContain(e.Substitute);
            }
            foreach (var name in new[] { "Kowalski", "Kowalskiej", "Kowalskiego", "Nowak", "Nowaka", "Nowakowi", "Marek", "Marka", "Markowi", "Anna", "Annie", "Maria" })
                words.ShouldNotContain(name, $"seed {seed}");
            map.Pseudonymize(Text).ShouldNotContain("50081200013");
            map.Pseudonymize(Text).ShouldNotContain("PL61 1090");
        }
    }

    [Fact]
    public void Surrogates_are_deterministic_per_seed_and_stable_per_original()
    {
        string Show(Mapping m) => string.Join("|", m.Entries.Select(e => e.Original + ">" + e.Substitute));
        Show(Build(3)).ShouldBe(Show(Build(3)));
        Enumerable.Range(1, 8).Select(s => Show(Build(s))).Distinct().Count().ShouldBeGreaterThan(1);

        var g = new SurrogateGenerator(3);
        g.Person("Marek", "Nowak", Gender.Male).ShouldBe(g.Person("Marek", "Nowak", Gender.Male));
        g.Identifier(IdentifierKind.Pesel, "50081200013").ShouldBe(g.Identifier(IdentifierKind.Pesel, "50081200013"));
    }

    [Fact]
    public void A_surrogate_has_the_inflection_class_of_the_original_and_matches_its_gender()
    {
        var names = FirstNameDictionary.Default;
        for (var seed = 0; seed < 50; seed++)
        {
            var m = new SurrogateGenerator(seed).FirstName("Marek", Gender.Male);
            Inflector.FirstName(m[0].Substitute, Gender.Male).Class.ShouldBe(Inflector.FirstName("Marek", Gender.Male).Class);
            names.Male.ShouldContain(m[0].Substitute);
            var f = new SurrogateGenerator(seed).FirstName("Maria", Gender.Female);
            names.Female.ShouldContain(f[0].Substitute);
        }
    }

    [Fact]
    public void Family_members_get_matching_surname_surrogates_in_either_order()
    {
        var a = new SurrogateGenerator(5);
        var m1 = a.Surname("Kowalski", Gender.Male)[0].Substitute;
        var f1 = a.Surname("Kowalska", Gender.Female)[0].Substitute;
        f1.ShouldBe(Inflector.Feminine(m1));
        var b = new SurrogateGenerator(5);
        var f2 = b.Surname("Kowalska", Gender.Female)[0].Substitute;
        b.Surname("Kowalski", Gender.Male)[0].Substitute.ShouldBe(Inflector.Masculine(f2));
    }

    [Fact]
    public void Surrogate_pesel_validates_and_decodes_to_1800_1899_keeping_the_sex_digit()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            foreach (var original in new[] { "50081200013", "85121500020" })
            {
                var e = new SurrogateGenerator(seed).Identifier(IdentifierKind.Pesel, original);
                e.Blocked.ShouldBeFalse();
                Checksums.IsValidPesel(e.Substitute).ShouldBeTrue(e.Substitute);
                Checksums.BirthDate(e.Substitute)!.Value.Year.ShouldBeInRange(1800, 1899);
                (e.Substitute[9] % 2).ShouldBe(original[9] % 2);
                e.Substitute.ShouldNotBe(original);
            }
        }
    }

    [Fact]
    public void Nip_regon_and_iban_come_only_from_reserved_ranges_and_otherwise_are_blocked()
    {
        var plain = new SurrogateGenerator(1);
        foreach (var (kind, value) in new[] { (IdentifierKind.Nip, "1234563218"), (IdentifierKind.Regon, "123456785"), (IdentifierKind.Iban, "PL61 1090 1014 0000 0712 1981 2874") })
        {
            var b = plain.Identifier(kind, value);
            b.Blocked.ShouldBeTrue();
            b.Substitute.ShouldStartWith("[BLOCKED_" + kind.ToString().ToUpperInvariant() + "_");
        }

        var ranges = new ReservedRanges("000", "000", "00000");
        for (var seed = 0; seed < 200; seed++)
        {
            var g = new SurrogateGenerator(seed, null, ranges);
            var nip = g.Identifier(IdentifierKind.Nip, "1234563218").Substitute;
            Checksums.IsValidNip(nip).ShouldBeTrue(nip);
            nip.ShouldStartWith("000");
            var regon = g.Identifier(IdentifierKind.Regon, "123456785").Substitute;
            Checksums.IsValidRegon(regon).ShouldBeTrue(regon);
            var iban = g.Identifier(IdentifierKind.Iban, "PL61 1090 1014 0000 0712 1981 2874").Substitute;
            Checksums.IsValidIban(iban).ShouldBeTrue(iban);
            iban.ShouldStartWith("PL");
            iban.Replace(" ", "")[4..].ShouldStartWith("00000");
        }
    }

    [Fact]
    public void Other_identifiers_never_leave_and_an_email_moves_to_the_reserved_domain()
    {
        var g = new SurrogateGenerator(2);
        g.Identifier(IdentifierKind.Phone, "+48 601 234 567").Blocked.ShouldBeTrue();
        g.Identifier(IdentifierKind.IdCard, "ABC412345").Blocked.ShouldBeTrue();
        g.Identifier(IdentifierKind.LandRegister, "WA1M/00012345/1").Blocked.ShouldBeTrue();
        var mail = g.Identifier(IdentifierKind.Email, "jan.testowy@example.com");
        mail.Blocked.ShouldBeFalse();
        mail.Substitute.ShouldEndWith("@example.com");
    }

    [Fact]
    public void A_person_the_rules_cannot_substitute_is_blocked_per_form_and_still_restores()
    {
        var g = new SurrogateGenerator(1);
        var entries = g.Person("Anna", "Lee", Gender.Female);
        var lee = entries.Where(e => e.Original == "Lee").ShouldHaveSingleItem();
        lee.Blocked.ShouldBeTrue();
        lee.Substitute.ShouldStartWith("[BLOCKED_PERSON_");
        var map = new Mapping();
        foreach (var e in entries) map.Add(e);
        map.Restore(map.Pseudonymize("Anna Lee")).ShouldBe("Anna Lee");
    }

    [Fact]
    public void Amounts_dates_and_institutions_come_out_unchanged()
    {
        const string plain = "Kwota 12 345,67 zł, dnia 2024-01-31, Sąd Rejonowy w Łodzi, Zakład Ubezpieczeń Społecznych.";
        var g = new SurrogateGenerator(9, SurrogateGenerator.Words(plain));
        g.Build(Persons, IdentifierDetector.Detect(plain)).Pseudonymize(plain).ShouldBe(plain);
    }

    [Fact]
    public void Mapping_rejects_ambiguous_entries_and_is_marked_sensitive()
    {
        var map = new Mapping();
        map.Add(new MappingEntry(IdentifierKind.Person, "Alfa", "Beta"));
        Should.Throw<InvalidOperationException>(() => map.Add(new MappingEntry(IdentifierKind.Person, "Gamma", "Beta")));
        Should.Throw<InvalidOperationException>(() => map.Add(new MappingEntry(IdentifierKind.Person, "Beta", "Delta")));
        Should.Throw<InvalidOperationException>(() => map.Add(new MappingEntry(IdentifierKind.Person, "Alfa", "Delta")));
        map.Add(new MappingEntry(IdentifierKind.Person, "Alfa", "Beta")); // the same pair again is fine
        typeof(Mapping).IsDefined(typeof(SensitiveContentAttribute), true).ShouldBeTrue();
        typeof(MappingEntry).IsDefined(typeof(SensitiveContentAttribute), true).ShouldBeTrue();
        typeof(PersonEntity).IsDefined(typeof(SensitiveContentAttribute), true).ShouldBeTrue();
    }
}
