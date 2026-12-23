namespace Squagle.Diagnostics;

public enum DocLineKind { Title, Heading, Bullet, Text }

public sealed record DocLine(DocLineKind Kind, string Text);

/// <summary>The pages in docs/ that the app shows itself (privacy, licences), built in so they open offline.</summary>
public static class AppDocs
{
    public static IReadOnlyList<DocLine> Privacy() => Parse(Read("privacy.md"));
    public static IReadOnlyList<DocLine> Licences() => Parse(Read("licences.md"));
    public static string LicenceTexts() => Read("licence-texts.txt");

    private static string Read(string name)
    {
        using var stream = typeof(AppDocs).Assembly.GetManifestResourceStream("docs." + name)
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    /// <summary>Headings, bullets and paragraphs; wrapped lines join up. That is all these pages use.</summary>
    public static IReadOnlyList<DocLine> Parse(string markdown)
    {
        var lines = new List<DocLine>();
        bool open = false; // the last line can still grow
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) { open = false; continue; }
            if (line.StartsWith("# ", StringComparison.Ordinal)) { lines.Add(new(DocLineKind.Title, line[2..])); open = false; }
            else if (line.StartsWith("## ", StringComparison.Ordinal)) { lines.Add(new(DocLineKind.Heading, line[3..])); open = false; }
            else if (line.StartsWith("- ", StringComparison.Ordinal)) { lines.Add(new(DocLineKind.Bullet, line[2..])); open = true; }
            else if (open) lines[^1] = lines[^1] with { Text = lines[^1].Text + " " + line };
            else { lines.Add(new(DocLineKind.Text, line)); open = true; }
        }
        return lines;
    }
}
