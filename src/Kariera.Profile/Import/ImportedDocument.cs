namespace Kariera.Profile.Import;

public enum DocumentKind { Pdf, Docx, Text, Pasted }

public enum ImportStatus { Ok, NeedsOcr, Failed }

/// <summary>
/// Result of importing a CV to plain text. Rule: a scanned or empty PDF is never returned as an empty "success";
/// it is <see cref="ImportStatus.NeedsOcr"/> with a message key the UI translates (OCR itself is out of scope).
/// </summary>
public sealed record ImportedDocument(
    string Text,
    DocumentKind Kind,
    int PageCount,
    IReadOnlyList<string> Warnings,
    ImportStatus Status = ImportStatus.Ok,
    string? MessageKey = null)
{
    public bool IsOk => Status == ImportStatus.Ok;
}

/// <summary>Message keys returned by the importer; the Polish texts live in the UI layer.</summary>
public static class ImportMessages
{
    public const string NeedsOcr = "import.needs_ocr";
    public const string Empty = "import.empty";
    public const string Unsupported = "import.unsupported_format";
    public const string Corrupt = "import.corrupt_file";
    public const string TooLarge = "import.too_large";
}
