namespace TirelessShopper.Core;

public sealed class ListEntry
{
    public uint ItemId { get; set; }

    public int Quantity { get; set; } = 1;

    /// <summary>Null leaves the choice to the shopper.</summary>
    public Currency? Currency { get; set; }
}

public sealed class ShoppingList
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    /// <summary>Whether the numbers are what to own afterwards, or what to buy on top.</summary>
    public bool IsTotal { get; set; } = true;

    public List<ListEntry> Entries { get; set; } = [];

    /// <summary>Adding something again raises the number.</summary>
    public void Add(uint item, int quantity, Currency? currency)
    {
        if (this.Entries.FirstOrDefault(x => x.ItemId == item && x.Currency == currency) is { } entry)
            entry.Quantity = (int)Math.Min((long)entry.Quantity + quantity, 9999);
        else
            this.Entries.Add(new ListEntry { ItemId = item, Quantity = Math.Clamp(quantity, 1, 9999), Currency = currency });
    }

    /// <summary>What to own afterwards. The bags are only looked at once, at the start.</summary>
    public IEnumerable<Want> Wants(ICharacter character)
    {
        var totals = new Dictionary<uint, long>();
        foreach (var entry in this.Entries.Where(x => x is { ItemId: > 0, Quantity: > 0 }))
        {
            long total = entry.Quantity;
            if (!this.IsTotal)
            {
                // The same item for two currencies means both numbers.
                total += totals.TryGetValue(entry.ItemId, out var before) ? before : character.Owned(entry.ItemId);
                totals[entry.ItemId] = total;
            }

            yield return new Want(entry.ItemId, total, entry.Currency);
        }
    }
}
