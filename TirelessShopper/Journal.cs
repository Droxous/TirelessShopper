namespace TirelessShopper;

public sealed record JournalLine(DateTime Time, string Text);

/// <summary>What happened since the game was started.</summary>
internal sealed class Journal
{
    private const int Most = 500;

    private readonly List<JournalLine> lines = [];

    public IReadOnlyList<JournalLine> Lines => this.lines;

    public void Add(string text)
    {
        Svc.Log.Information(text);
        this.lines.Add(new JournalLine(DateTime.Now, text));
        if (this.lines.Count > Most)
            this.lines.RemoveRange(0, this.lines.Count - Most);
    }
}
