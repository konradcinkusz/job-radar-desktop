using Kariera.Core.Domain;
using Kariera.Storage;

namespace Kariera.Storage.Tests;

/// <summary>A temp directory holding a database; deleted on dispose. All data is synthetic.</summary>
internal sealed class TempDb : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("kariera-storage-").FullName;
    public string Path => System.IO.Path.Combine(Dir, "kariera.db");
    public SqliteKarieraStore Open() => new(Path, new FileKeyProtector());
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(Dir, true); } catch (IOException) { } }
}

internal static class Samples
{
    public static readonly Fact Fact = new("f1", FactKind.Skill, "Wózek widłowy UDT", "uprawnienia UDT", "s1", true, new DateOnly(2020, 1, 31), null);
    public static readonly SourceDocument Source = new("s1", "cv-jan-testowy.txt", "Jan Testowy — magazynier. Uprawnienia UDT.", new DateTimeOffset(2026, 3, 1, 10, 0, 0, TimeSpan.Zero));
    public static readonly SearchCriteria Criteria = new(["magazynier"], ["staż"], "mazowieckie", "Warszawa", true, ["UoP"], 5200m, 70);
    public static readonly Offer Offer = new("o1", OfferOrigin.UserPasted, "paste", "https://example.invalid/o1", "Magazynier", "Firma Przykładowa", "Warszawa", "Opis oferty", "5500 PLN", new DateTimeOffset(2026, 3, 2, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 3, 3, 0, 0, 0, TimeSpan.Zero), OfferStatus.Seen);
    public static readonly OfferEvaluation Evaluation = new("o1", 72, [new RequirementMatch("UDT", MatchState.Met, "f1", "uprawnienia UDT"), new RequirementMatch("Angielski", MatchState.Unknown, null, null)], ["brak widełek"], 0.8);
    public static readonly Direction Direction = new("d1", "Logistyka", 80, ["f1"], ["język"], "Duży popyt", "synthetic-pack");
    public static readonly JobApplication Application = new("a1", "o1", new DateOnly(2026, 3, 5), ApplicationStatus.Sent, "wysłane mailem", new DateOnly(2026, 3, 12));
}
