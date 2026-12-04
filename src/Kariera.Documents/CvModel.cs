namespace Kariera.Documents;

public enum CvLayout { Classic, Sidebar, Compact }

public enum CvSectionKind { Experience, Education, Skills, Certifications, Languages }

/// <summary>Contact data typed by the user. It is not a "fact" about the career and is excluded from the grounding check.</summary>
public sealed record CvContact(string FullName, string? Email = null, string? Phone = null, string? City = null);

/// <summary>A line of model-written text with the approved fact ids it is based on. Without fact ids it does not reach a document.</summary>
public sealed record CvBullet(string Text, IReadOnlyList<string> FactIds);

/// <summary>One entry of a section, born from one approved fact (<see cref="FactId"/>).</summary>
public sealed record CvEntry(string FactId, string Title, string? Period, IReadOnlyList<CvBullet> Bullets);

public sealed record CvSection(CvSectionKind Kind, IReadOnlyList<CvEntry> Entries);

/// <summary>The CV model every renderer (HTML, DOCX, PDF) consumes. Built only from approved facts. <see cref="Photo"/> is null unless the user explicitly asked for it.</summary>
public sealed record CvDocument(CvContact Contact, string Language, CvBullet? Summary, IReadOnlyList<CvSection> Sections, byte[]? Photo = null)
{
    public CvSection? Section(CvSectionKind kind) => Sections.FirstOrDefault(s => s.Kind == kind);
}
