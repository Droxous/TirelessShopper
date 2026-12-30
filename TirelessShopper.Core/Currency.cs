namespace TirelessShopper.Core;

/// <summary>What shops are paid with. Other plugins use these numbers too, so they never change.</summary>
public enum Currency
{
    BicolorGemstone = 0,
    CompanySeal = 1,
    Gil = 2,
    Hunt = 3,
    Mgp = 4,
    Pvp = 5,
    Scrip = 6,
    Tomestone = 7,
    Firmament = 8,
    Cosmocredit = 9,
    OccultCrescent = 10,
}

public static class Currencies
{
    public const uint Gil = 1;

    /// <summary>The seals of the Maelstrom, the Order of the Twin Adder and the Immortal Flames.</summary>
    public static readonly uint[] Seals = [20, 21, 22];

    /// <summary>The game items behind each currency. Tomestones come and go, so the game tells which there are.</summary>
    private static readonly Dictionary<Currency, uint[]> Fixed = new()
    {
        [Currency.BicolorGemstone] = [26807],
        [Currency.CompanySeal] = Seals,
        [Currency.Gil] = [Gil],
        // Allied Seals, Centurio Seals, Sacks of Nuts.
        [Currency.Hunt] = [27, 10307, 26533],
        [Currency.Mgp] = [29],
        // Wolf Marks, Trophy Crystals.
        [Currency.Pvp] = [25, 36656],
        // Purple and orange, then the white ones of older gear.
        [Currency.Scrip] = [33913, 33914, 41784, 41785, 25199, 25200],
        [Currency.Firmament] = [28063],
        [Currency.Cosmocredit] = [45690],
        // Enlightenment Silver and Gold Pieces, Sanguinite, Enlightenment Silver and Gold Obols.
        [Currency.OccultCrescent] = [45043, 45044, 47868, 51975, 51976],
    };

    public static string Name(this Currency currency) => currency switch
    {
        Currency.BicolorGemstone => "Bicolor gemstones",
        Currency.CompanySeal => "Company seals",
        Currency.Gil => "Gil",
        Currency.Hunt => "Hunt",
        Currency.Mgp => "MGP",
        Currency.Pvp => "PvP",
        Currency.Scrip => "Scrips",
        Currency.Tomestone => "Tomestones",
        Currency.Firmament => "Firmament",
        Currency.Cosmocredit => "Cosmocredits",
        Currency.OccultCrescent => "Occult Crescent",
        _ => currency.ToString(),
    };

    public static IReadOnlyList<uint> Items(Currency currency, IReadOnlyCollection<uint> tomestones) =>
        currency == Currency.Tomestone ? [.. tomestones] : Fixed[currency];

    public static Currency? Of(uint item, IReadOnlyCollection<uint> tomestones)
    {
        if (tomestones.Contains(item))
            return Currency.Tomestone;
        foreach (var (currency, items) in Fixed)
        {
            if (items.Contains(item))
                return currency;
        }

        return null;
    }
}
