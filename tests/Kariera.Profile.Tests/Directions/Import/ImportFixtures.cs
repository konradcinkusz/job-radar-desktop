using Kariera.Profile.Directions.Import;

namespace Kariera.Profile.Tests.Directions.Import;

/// <summary>
/// Tiny synthetic ESCO-shaped CSV fixtures. They are invented for these tests and copy no real ESCO data. Polish letters are written as
/// escapes so this source file stays free of Polish text (Polish lives only in embedded resources and data).
/// </summary>
internal static class ImportFixtures
{
    public const string Licence = "Licencja testowa (TO-VERIFY), dane syntetyczne";
    public const string RetrievedOn = "2026-12-01";

    public static string Uuid(string tail) => "00000000-0000-4000-8000-" + tail.PadLeft(12, '0');
    public static string OccUri(string tail) => "http://data.europa.eu/esco/occupation/" + Uuid(tail);
    public static string SkillUri(string tail) => "http://data.europa.eu/esco/skill/" + Uuid(tail);
    public static string OccId(string tail) => "esco_" + Uuid(tail);
    public static string SkillId(string tail) => "esco_" + Uuid(tail);

    /// <summary>Occupation a1 (essential b1, b2), a2 (essential b3 and one missing skill), a3 (only an optional relation).</summary>
    public static EscoFiles Esco() => new(OccupationsCsv(), SkillsCsv(), RelationsCsv());

    public static string OccupationsCsv() => Lines(
        "conceptUri,preferredLabel,code",
        $"{OccUri("a1")},Operator testowej kasy,1111",
        $"{OccUri("a2")},Układacz testowego towaru,2222",
        $"{OccUri("a3")},\"Pomocnik, bez zależności\",3333");

    public static string SkillsCsv() => Lines(
        "conceptUri,preferredLabel,altLabels",
        $"{SkillUri("b1")},Obsługa kasy fiskalnej,\"kasa fiskalna",
        "kasjer testowy\"",
        $"{SkillUri("b2")},Obsługa klienta,obsługa klientów|kontakt z klientem",
        $"{SkillUri("b3")},Układanie towaru na półkach,",
        $"{SkillUri("b4")},Nieużywana umiejętność testowa,");

    public static string RelationsCsv() => Lines(
        "occupationUri,relationType,skillUri",
        $"{OccUri("a1")},essential,{SkillUri("b1")}",
        $"{OccUri("a1")},essential,{SkillUri("b2")}",
        $"{OccUri("a1")},optional,{SkillUri("b3")}",
        $"{OccUri("a2")},essential,{SkillUri("b3")}",
        $"{OccUri("a2")},essential,{SkillUri("zz")}",
        $"{OccUri("a3")},optional,{SkillUri("b1")}");

    /// <summary>Demand table with a semicolon delimiter (the reader must detect it). Only a1 gets a row.</summary>
    public static string DemandCsv() => Lines(
        "occupation_id;note;source_ref",
        $"{OccId("a1")};Zapotrzebowanie wysokie (przykład testowy);Dane testowe nr 1");

    public static string PermitsCsv() => Lines(
        "id,name,synonyms,occupation_ids,source_ref",
        $"test_permit,Uprawnienie testowe,uprawnienie testowe,{OccId("a2")},Przepis testowy 1");

    public static string TrainingsCsv() => Lines(
        "id,name,covers,source_ref",
        $"test_course,Kurs testowy obsługi kasy,{SkillId("b1")}|{SkillId("b2")},Katalog testowy 1");

    public static string SupportCsv() => Lines(
        "id,name,description,provision_ref,source_ref",
        "test_registration,Rejestracja testowa,Opis testowy rejestracji,TO-VERIFY: przepis testowy,Usługa testowa 1");

    public static PackBuildInput FullInput(string? licence = Licence) => new(
        Version: "test-1",
        Pack: new Provenance("Import testowy", licence!, RetrievedOn),
        Esco: Esco(),
        DemandCsv: DemandCsv(),
        PermitsCsv: PermitsCsv(),
        TrainingsCsv: TrainingsCsv(),
        SupportCsv: SupportCsv());

    public static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";
}

/// <summary>A temporary folder deleted at the end of the test.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder() => Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kariera-occ-" + Guid.NewGuid().ToString("N"));

    public string Path { get; }

    public void Dispose()
    {
        if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
    }
}
