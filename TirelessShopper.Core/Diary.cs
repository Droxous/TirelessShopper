using System.Text.Json;

namespace TirelessShopper.Core;

public sealed record DiaryPrice(string Name, uint Item, uint Amount);

public sealed record DiaryEntry(DateTime Time, uint ItemId, string Item, long Count, DiaryPrice[] Paid, string Vendor, string Zone, string By);

/// <summary>Remembers what was bought, one line of the file for each purchase.</summary>
public sealed class Diary
{
    private const int Most = 5000;

    private readonly string file;
    private readonly List<DiaryEntry> entries = [];

    public Diary(string file)
    {
        this.file = file;
        if (!File.Exists(file))
            return;
        foreach (var line in File.ReadLines(file))
        {
            try
            {
                if (JsonSerializer.Deserialize<DiaryEntry>(line) is { Item: not null, Paid: not null } entry)
                    this.entries.Add(entry);
            }
            catch (JsonException)
            {
                // The game was closed while it was written. The other lines are fine.
            }
        }

        if (this.entries.Count > Most)
        {
            this.entries.RemoveRange(0, this.entries.Count - Most);
            File.WriteAllLines(file, this.entries.Select(x => JsonSerializer.Serialize(x)));
        }
    }

    public IReadOnlyList<DiaryEntry> Entries => this.entries;

    public void Add(DiaryEntry entry)
    {
        this.entries.Add(entry);
        File.AppendAllText(this.file, JsonSerializer.Serialize(entry) + "\n");
    }

    public void Clear()
    {
        this.entries.Clear();
        File.Delete(this.file);
    }
}
