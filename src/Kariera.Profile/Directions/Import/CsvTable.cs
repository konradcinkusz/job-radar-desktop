using System.Text;

namespace Kariera.Profile.Directions.Import;

/// <summary>Stable codes of converter failures. The message always starts with the code.</summary>
public static class ImportCodes
{
    public const string Header = "IMP-001";
    public const string Column = "IMP-002";
    public const string RowShape = "IMP-003";
    public const string Quote = "IMP-004";
    public const string Reference = "IMP-005";
    public const string Required = "IMP-006";
    public const string Duplicate = "IMP-007";
    public const string Licence = "IMP-008";
    public const string Format = "IMP-009";
}

/// <summary>A refused conversion. Input is never partly used: the whole conversion stops.</summary>
public sealed class ImportException(string code, string message) : Exception($"{code} {message}")
{
    public string Code { get; } = code;
}

/// <summary>One data row of a CSV table. Values are trimmed; <see cref="Line"/> is the 1-based line where the row starts, for messages.</summary>
public sealed record CsvRow(int Line, IReadOnlyDictionary<string, string> Values)
{
    public string Get(string column) => Values.TryGetValue(column, out var v) ? v : string.Empty;
}

/// <summary>
/// Minimal CSV reader for converter inputs. It accepts a comma or a semicolon delimiter (chosen from the header line), double-quoted fields
/// with doubled quotes, line breaks inside quoted fields, LF/CRLF line ends and a UTF-8 byte-order mark. The first record is the header;
/// a data row whose field count differs from the header is refused, and rows with all fields blank are skipped.
/// </summary>
public static class CsvTable
{
    public static IReadOnlyList<CsvRow> Parse(string text, string fileName, params string[] requiredColumns)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        if (text.Trim().Length == 0) throw new ImportException(ImportCodes.Header, $"{fileName}: the file is empty.");

        var records = ReadRecords(text, DetectDelimiter(text), fileName);
        var header = records[0].Fields.Select(h => h.Trim()).ToList();
        if (header.Any(h => h.Length == 0)) throw new ImportException(ImportCodes.Header, $"{fileName}: a header name is empty.");
        if (header.Distinct(StringComparer.OrdinalIgnoreCase).Count() != header.Count)
            throw new ImportException(ImportCodes.Header, $"{fileName}: a header name is repeated.");
        foreach (var required in requiredColumns)
            if (!header.Contains(required, StringComparer.OrdinalIgnoreCase))
                throw new ImportException(ImportCodes.Column, $"{fileName}: missing column '{required}'.");

        var rows = new List<CsvRow>();
        for (var r = 1; r < records.Count; r++)
        {
            var (line, fields) = records[r];
            if (fields.All(f => f.Trim().Length == 0)) continue;
            if (fields.Count != header.Count)
                throw new ImportException(ImportCodes.RowShape, $"{fileName} line {line}: expected {header.Count} fields, found {fields.Count}.");
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < header.Count; c++) values[header[c]] = fields[c].Trim();
            rows.Add(new CsvRow(line, values));
        }
        return rows;
    }

    /// <summary>Returns the trimmed value, or refuses the row (IMP-006) when it is empty.</summary>
    public static string RequiredValue(CsvRow row, string column, string fileName)
    {
        var value = row.Get(column);
        if (value.Length == 0) throw new ImportException(ImportCodes.Required, $"{fileName} line {row.Line}: '{column}' is empty.");
        return value;
    }

    private static char DetectDelimiter(string text)
    {
        var firstLine = text.Split('\n', 2)[0];
        var semicolons = firstLine.Count(c => c == ';');
        var commas = firstLine.Count(c => c == ',');
        return semicolons > commas ? ';' : ',';
    }

    private static List<(int Line, List<string> Fields)> ReadRecords(string text, char delimiter, string fileName)
    {
        var records = new List<(int Line, List<string> Fields)>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var line = 1;
        var recordLine = 1;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else if (c == '\n') { field.Append('\n'); line++; }
                else if (c != '\r') field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == delimiter) { fields.Add(field.ToString()); field.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                fields.Add(field.ToString());
                field.Clear();
                records.Add((recordLine, fields));
                fields = [];
                line++;
                recordLine = line;
            }
            else field.Append(c);
        }

        if (inQuotes) throw new ImportException(ImportCodes.Quote, $"{fileName}: a quoted field is not closed (line {recordLine}).");
        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            records.Add((recordLine, fields));
        }
        if (records.Count == 0) throw new ImportException(ImportCodes.Header, $"{fileName}: the header row is missing.");
        return records;
    }
}
