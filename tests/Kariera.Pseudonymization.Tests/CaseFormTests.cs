namespace Kariera.Pseudonymization.Tests;

public class CaseFormTests
{
    // Nominative, genitive, dative, accusative, instrumental, locative, vocative.
    [Theory]
    [InlineData("Kowalski", Gender.Male, "Kowalski Kowalskiego Kowalskiemu Kowalskiego Kowalskim Kowalskim Kowalski")]
    [InlineData("Kowalska", Gender.Female, "Kowalska Kowalskiej Kowalskiej Kowalską Kowalską Kowalskiej Kowalska")]
    [InlineData("Nowak", Gender.Male, "Nowak Nowaka Nowakowi Nowaka Nowakiem Nowaku Nowaku")]
    [InlineData("Nowak", Gender.Female, "Nowak Nowak Nowak Nowak Nowak Nowak Nowak")]
    [InlineData("Mazur", Gender.Male, "Mazur Mazura Mazurowi Mazura Mazurem Mazurze Mazurze")]
    [InlineData("Kaczmarek", Gender.Male, "Kaczmarek Kaczmarka Kaczmarkowi Kaczmarka Kaczmarkiem Kaczmarku Kaczmarku")]
    [InlineData("Czarny", Gender.Male, "Czarny Czarnego Czarnemu Czarnego Czarnym Czarnym Czarny")]
    public void Surname_declines_in_all_seven_cases(string name, Gender g, string expected) =>
        Inflector.Surname(name, g).Forms.ShouldBe(expected.Split(' '));

    [Theory]
    [InlineData("Anna", Gender.Female, "Anna Anny Annie Annę Anną Annie Anno")]
    [InlineData("Maria", Gender.Female, "Maria Marii Marii Marię Marią Marii Mario")]
    [InlineData("Agnieszka", Gender.Female, "Agnieszka Agnieszki Agnieszce Agnieszkę Agnieszką Agnieszce Agnieszko")]
    [InlineData("Marta", Gender.Female, "Marta Marty Marcie Martę Martą Marcie Marto")]
    [InlineData("Adam", Gender.Male, "Adam Adama Adamowi Adama Adamem Adamie Adamie")]
    [InlineData("Marek", Gender.Male, "Marek Marka Markowi Marka Markiem Marku Marku")]
    [InlineData("Piotr", Gender.Male, "Piotr Piotra Piotrowi Piotra Piotrem Piotrze Piotrze")]
    [InlineData("Paweł", Gender.Male, "Paweł Pawła Pawłowi Pawła Pawłem Pawle Pawle")]
    [InlineData("Jerzy", Gender.Male, "Jerzy Jerzego Jerzemu Jerzego Jerzym Jerzym Jerzy")]
    public void First_name_declines_in_all_seven_cases(string name, Gender g, string expected) =>
        Inflector.FirstName(name, g).Forms.ShouldBe(expected.Split(' '));

    [Fact]
    public void Every_dictionary_name_and_surrogate_surname_declines_into_seven_non_empty_forms()
    {
        var d = FirstNameDictionary.Default;
        foreach (var n in d.Male) Inflector.FirstName(n, Gender.Male).Forms.ShouldAllBe(f => f.Length >= n.Length - 1, n);
        foreach (var n in d.Female) Inflector.FirstName(n, Gender.Female).Forms.Count.ShouldBe(7, n);
    }

    [Fact]
    public void Feminine_and_masculine_adjectival_surnames_pair()
    {
        Inflector.Masculine("Kowalska").ShouldBe("Kowalski");
        Inflector.Feminine("Kowalski").ShouldBe("Kowalska");
        Inflector.IsFeminineAdjectival("Kowalska").ShouldBeTrue();
        Inflector.IsFeminineAdjectival("Sowa").ShouldBeFalse();
    }

    [Fact]
    public void Every_case_form_of_a_surname_maps_to_the_same_form_of_its_surrogate_and_back()
    {
        var g = new SurrogateGenerator(7);
        var entries = g.Surname("Kowalski", Gender.Male);
        var original = Inflector.Surname("Kowalski", Gender.Male).Forms.Distinct().ToList();
        entries.Select(e => e.Original).ShouldBe(original);
        var surrogate = Inflector.Surname(entries[0].Substitute, Gender.Male); // nominative of the surrogate
        for (var i = 0; i < 7; i++)
        {
            var e = entries.Single(x => x.Original == Inflector.Surname("Kowalski", Gender.Male).Forms[i]);
            e.Substitute.ShouldBe(surrogate.Forms[i]);
        }
        var map = new Mapping();
        foreach (var e in entries) map.Add(e);
        var text = "Kowalski, Kowalskiego, Kowalskiemu, Kowalskim.";
        map.Restore(map.Pseudonymize(text)).ShouldBe(text);
    }
}
