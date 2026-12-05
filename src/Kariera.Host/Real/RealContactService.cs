using System.Text.RegularExpressions;
using Kariera.Core.Abstractions;
using Kariera.Gateway.Client;
using Kariera.Host.Services;
using Kariera.Pseudonymization;

namespace Kariera.Host.Real;

/// <summary>
/// Reads the user's contact details from the encrypted store. <see cref="GetProfileAsync"/> is the real thing (typed by the user);
/// <see cref="EffectiveAsync"/> falls back to the FIRST-LINE-OF-CV NAME GUESS only when no profile was saved. The guess is a stop-gap kept so that a person who skipped the
/// contact step still gets their surname masked; it is never shown as the user's own data and a saved profile always wins.
/// </summary>
internal sealed class ContactStore(IKarieraStore store)
{
    public Task<ContactProfile?> GetProfileAsync(CancellationToken ct) =>
        store.GetAsync<ContactProfile>(HostCollections.Settings, HostCollections.ContactId, ct);

    public async Task<bool> IsSkippedAsync(CancellationToken ct) =>
        await store.GetAsync<SkippedMarker>(HostCollections.Settings, HostCollections.ContactSkippedId, ct) is not null;

    public Task SaveProfileAsync(ContactProfile profile, CancellationToken ct) =>
        store.SaveAsync(HostCollections.Settings, HostCollections.ContactId, profile, ct);

    public Task MarkSkippedAsync(CancellationToken ct) =>
        store.SaveAsync(HostCollections.Settings, HostCollections.ContactSkippedId, new SkippedMarker(true), ct);

    /// <summary>The profile, else the fallback guess, else null.</summary>
    public async Task<ContactProfile?> EffectiveAsync(CancellationToken ct)
    {
        var profile = await GetProfileAsync(ct);
        if (profile is not null && !string.IsNullOrWhiteSpace(profile.FullName)) return profile;
        var guess = await store.GetAsync<ContactProfile>(HostCollections.Settings, HostCollections.ContactGuessId, ct);
        return guess is not null && !string.IsNullOrWhiteSpace(guess.FullName) ? guess : null;
    }

    /// <summary>FALLBACK ONLY: remembers the first line of an imported CV as a name when no contact profile exists. A wrong guess costs nothing (an extra word is masked).</summary>
    public async Task RememberGuessFromCvAsync(string cvText, CancellationToken ct)
    {
        if (await GetProfileAsync(ct) is not null) return;
        var first = cvText.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (first is null) return;
        var words = first.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var looksLikeName = words.Length is >= 2 and <= 3 && words.All(w => w.Length <= 30 && char.IsUpper(w[0]) && w.All(c => char.IsLetter(c) || c == '-'));
        if (looksLikeName) await store.SaveAsync(HostCollections.Settings, HostCollections.ContactGuessId, new ContactProfile(first), ct);
    }

    private sealed record SkippedMarker(bool Skipped);
}

/// <summary>Turns a contact profile into what the pseudonymiser should mask in every request: the person (all case forms), e-mail, phone (written in several ways), city and links.</summary>
internal static partial class ContactEntities
{
    public static PseudonymContext From(ContactProfile? c)
    {
        if (c is null || string.IsNullOrWhiteSpace(c.FullName)) return PseudonymContext.Empty;
        var parts = c.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var persons = new List<PersonEntity>();
        var entities = new List<KnownEntity>();
        if (parts.Length >= 2) persons.Add(new PersonEntity(parts[0], parts[^1]));
        foreach (var middle in parts.Skip(1).Take(Math.Max(0, parts.Length - 2))) entities.Add(new KnownEntity(IdentifierKind.FirstName, middle));
        if (!string.IsNullOrWhiteSpace(c.Email)) entities.Add(new KnownEntity(IdentifierKind.Email, c.Email));
        foreach (var phone in PhoneForms(c.Phone)) entities.Add(new KnownEntity(IdentifierKind.Phone, phone));
        if (!string.IsNullOrWhiteSpace(c.City)) entities.Add(new KnownEntity(IdentifierKind.Address, c.City));
        foreach (var link in c.LinkList.SelectMany(LinkForms)) entities.Add(new KnownEntity(IdentifierKind.Address, link));
        return new PseudonymContext(persons, entities.DistinctBy(e => e.Value, StringComparer.OrdinalIgnoreCase).ToList());
    }

    // "601 234 567", "601234567", "+48 601 234 567", "+48601234567" are all the same number to a reader.
    private static IEnumerable<string> PhoneForms(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) yield break;
        var raw = phone.Trim();
        var digits = new string(raw.Where(char.IsAsciiDigit).ToArray());
        var national = digits.Length == 11 && digits.StartsWith("48", StringComparison.Ordinal) ? digits[2..] : digits;
        var forms = new List<string> { raw, digits, national };
        if (national.Length == 9)
        {
            forms.Add($"{national[..3]} {national[3..6]} {national[6..]}");
            forms.Add($"+48 {national[..3]} {national[3..6]} {national[6..]}");
            forms.Add($"+48{national}");
            forms.Add($"48{national}");
        }
        foreach (var f in forms.Distinct(StringComparer.Ordinal)) if (f.Length >= 7) yield return f;
    }

    // The link as typed and without the scheme / trailing slash (people write "linkedin.com/in/x" in a CV).
    private static IEnumerable<string> LinkForms(string link)
    {
        yield return link;
        var bare = SchemeRegex().Replace(link, "").TrimEnd('/');
        if (bare.Length > 0 && bare != link) yield return bare;
    }

    [GeneratedRegex(@"^https?://(www\.)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SchemeRegex();
}

/// <summary>Contact details in the encrypted store; every save is validated by <see cref="ContactValidator"/>. "Delete everything" destroys the store key, and with it the profile.</summary>
internal sealed class RealContactService(ContactStore contacts) : IContactService
{
    public async Task<ContactStateDto> GetAsync(CancellationToken ct = default) => await StateAsync(ct);

    public async Task<ContactStateDto> SaveAsync(ContactProfile profile, CancellationToken ct = default)
    {
        await contacts.SaveProfileAsync(ContactValidator.Validate(profile), ct);
        return await StateAsync(ct);
    }

    public async Task<ContactStateDto> SkipAsync(CancellationToken ct = default)
    {
        if (await contacts.GetProfileAsync(ct) is null) await contacts.MarkSkippedAsync(ct);
        return await StateAsync(ct);
    }

    private async Task<ContactStateDto> StateAsync(CancellationToken ct)
    {
        var p = await contacts.GetProfileAsync(ct);
        return p is null || string.IsNullOrWhiteSpace(p.FullName)
            ? new ContactStateDto(false, await contacts.IsSkippedAsync(ct), "", null, null, null, [])
            : new ContactStateDto(true, false, p.FullName, p.Email, p.Phone, p.City, p.LinkList);
    }
}
