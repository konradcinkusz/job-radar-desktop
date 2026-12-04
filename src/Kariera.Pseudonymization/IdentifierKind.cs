using Kariera.Contracts;

namespace Kariera.Pseudonymization;

/// <summary>What a detected span is. The first block are identifiers found by pattern (and checksum where one exists); the second are entities the case already knows or the first-name dictionary.</summary>
public enum IdentifierKind
{
    Pesel, Nip, Regon, Krs, Iban, LandRegister, IdCard, Phone, Email, CaseNumber, BailiffCase, Plate,
    Person, Address, Firm, FirstName,
}

/// <summary>One detected span of the text. <see cref="Value"/> is the original text and so is client content.</summary>
[SensitiveContent]
public sealed record Detection(IdentifierKind Kind, int Start, int Length, string Value)
{
    public int End => Start + Length;
}

/// <summary>An entity the case already knows (interview, registers): a person's full name, an address, a JDG or s.c. firm name that contains a surname. Fed by N-K.06.</summary>
[SensitiveContent]
public sealed record KnownEntity(IdentifierKind Kind, string Value);
