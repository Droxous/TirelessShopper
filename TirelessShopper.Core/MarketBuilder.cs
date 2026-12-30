namespace TirelessShopper.Core;

public readonly record struct GilRow(uint Item, uint Price, bool IsHq, uint[] Quests, uint Achievement);

/// <param name="CostKinds">0 item, 1 high quality item, 2 number of a tomestone, 3 number of a special currency.</param>
public sealed record ExchangeRow((uint Item, uint Amount)[] Gets, uint[] CostItems, uint[] CostAmounts, byte[] CostKinds, uint Quest, uint Achievement);

public sealed record ExchangeSheet(string Name, uint Quest, uint Festival, byte CurrencyUse, ExchangeRow[] Rows);

public readonly record struct SealRow(uint Item, uint Price, byte Rank, int RankTab, int KindTab);

/// <summary>The game's sheets about shops, as plain data.</summary>
public sealed class ShopSheets
{
    public required IEnumerable<(uint Id, uint[] Handlers)> Vendors { get; init; }

    public Dictionary<uint, (string Name, uint Quest, uint Festival, GilRow[] Rows)> GilShops { get; init; } = [];

    public Dictionary<uint, ExchangeSheet> Exchanges { get; init; } = [];

    /// <summary>Catalogs with the series of each category, and the exchanges on the pages of each series.</summary>
    public Dictionary<uint, (string Name, uint Quest, uint[] Series)> Catalogs { get; init; } = [];

    public Dictionary<uint, uint[]> CatalogSeries { get; init; } = [];

    public Dictionary<uint, (byte Company, SealRow[] Rows)> SealShops { get; init; } = [];

    /// <summary>Menus, and the handlers behind their entries.</summary>
    public Dictionary<uint, (string Name, uint[] Entries)> Topics { get; init; } = [];

    /// <summary>Handlers that only lead on to another one.</summary>
    public Dictionary<uint, (string Name, uint Target, uint Quest)> Gates { get; init; } = [];

    /// <summary>Scripted dialogues, and the shops they open.</summary>
    public Dictionary<uint, (string Name, uint[] Shops)> Talks { get; init; } = [];

    /// <summary>The bicolor gemstone shops by vendor.</summary>
    public Dictionary<uint, uint[]> FateShops { get; init; } = [];

    /// <summary>Which item a tomestone is, by its number.</summary>
    public Dictionary<uint, uint> Tomestones { get; init; } = [];

    /// <summary>Which item a special currency is, by its number.</summary>
    public Func<uint, uint> SpecialCurrency { get; init; } = _ => 0;
}

/// <summary>Puts the sheets together into shops, and finds the way through the menus to each of them.</summary>
public static class MarketBuilder
{
    /// <summary>Shops that the developers left in the data to try currencies out.</summary>
    private const byte CurrencyTest = 5;
    private const int DeepestMenu = 5;

    public static IReadOnlyList<Shop> Build(ShopSheets sheets)
    {
        var shops = new Dictionary<uint, Shop>();
        foreach (var (vendor, handlers) in sheets.Vendors)
        {
            uint[] entries = [.. handlers.Where(x => x != 0)];
            for (var i = 0; i < entries.Length; i++)
                Follow(sheets, shops, vendor, entries[i], [new MenuStep(entries[i], NameOf(sheets, entries[i]), i)], [], 0);

            if (!sheets.FateShops.TryGetValue(vendor, out var gemShops) || entries.Length == 0)
                continue;
            // They hang on the vendor and not on the dialogue. Which of them opens depends on the shared FATE rank.
            var talk = Array.FindLastIndex(entries, sheets.Talks.ContainsKey);
            var first = Math.Max(talk, 0);
            foreach (var shop in gemShops.Where(x => x != 0).Distinct())
                Add(sheets, shops, vendor, shop, [new MenuStep(entries[first], "", first), new MenuStep(shop, "", 0, true)], []);
        }

        return [.. shops.Values.Where(x => x.Offers.Count > 0)];
    }

    private static void Follow(ShopSheets sheets, Dictionary<uint, Shop> shops, uint vendor, uint handler, MenuStep[] path, uint[] quests, int depth)
    {
        if (depth > DeepestMenu)
            return;

        if (sheets.Gates.TryGetValue(handler, out var gate))
        {
            Follow(sheets, shops, vendor, gate.Target, path, gate.Quest == 0 ? quests : [.. quests, gate.Quest], depth + 1);
        }
        else if (sheets.Topics.TryGetValue(handler, out var topic))
        {
            uint[] entries = [.. topic.Entries.Where(x => x != 0)];
            for (var i = 0; i < entries.Length; i++)
                Follow(sheets, shops, vendor, entries[i], [.. path, new MenuStep(entries[i], NameOf(sheets, entries[i]), i)], quests, depth + 1);
        }
        else if (sheets.Talks.TryGetValue(handler, out var talk))
        {
            uint[] entries = [.. talk.Shops.Where(x => x != 0).Distinct()];
            for (var i = 0; i < entries.Length; i++)
                Follow(sheets, shops, vendor, entries[i], [.. path, new MenuStep(entries[i], NameOf(sheets, entries[i]), i, true)], quests, depth + 1);
        }
        else
        {
            Add(sheets, shops, vendor, handler, path, quests);
        }
    }

    private static string NameOf(ShopSheets sheets, uint handler)
    {
        for (var i = 0; i < DeepestMenu; i++)
        {
            if (!sheets.Gates.TryGetValue(handler, out var gate))
                break;
            if (gate.Name.Length > 0)
                return gate.Name;
            handler = gate.Target;
        }

        return sheets.GilShops.TryGetValue(handler, out var gil) ? gil.Name
            : sheets.Exchanges.TryGetValue(handler, out var exchange) ? exchange.Name
            : sheets.Catalogs.TryGetValue(handler, out var catalog) ? catalog.Name
            : sheets.Topics.TryGetValue(handler, out var topic) ? topic.Name
            : sheets.Talks.TryGetValue(handler, out var talk) ? talk.Name
            : "";
    }

    private static void Add(ShopSheets sheets, Dictionary<uint, Shop> shops, uint vendor, uint id, MenuStep[] path, uint[] quests)
    {
        if (!shops.TryGetValue(id, out var shop))
        {
            if (Create(sheets, id) is not { } created)
                return;
            shops[id] = shop = created;
        }

        if (!shop.Counters.Any(x => x.VendorId == vendor))
            shop.Counters.Add(new Counter(vendor, path, quests));
    }

    private static Shop? Create(ShopSheets sheets, uint id)
    {
        if (sheets.GilShops.TryGetValue(id, out var gil))
        {
            return new Shop
            {
                Id = id,
                Kind = ShopKind.Gil,
                Name = gil.Name,
                Quests = Some(gil.Quest),
                Festival = gil.Festival,
                Offers = [.. gil.Rows.Where(x => x is { Item: > 0, Price: > 0 }).Select(x => new Offer
                {
                    ItemId = x.Item,
                    IsHq = x.IsHq,
                    Costs = [new Price(Currencies.Gil, x.Price)],
                    Currency = Currency.Gil,
                    Quests = [.. x.Quests.Where(y => y != 0)],
                    Achievement = x.Achievement,
                })],
            };
        }

        if (sheets.Exchanges.TryGetValue(id, out var exchange))
        {
            return new Shop
            {
                Id = id,
                Kind = ShopKind.Exchange,
                Name = exchange.Name,
                Quests = Some(exchange.Quest),
                Festival = exchange.Festival,
                Offers = ReadRows(sheets, exchange, default, []),
            };
        }

        if (sheets.Catalogs.TryGetValue(id, out var catalog))
        {
            var offers = new List<Offer>();
            foreach (var series in catalog.Series.Where(x => x != 0))
            {
                var pages = sheets.CatalogSeries.GetValueOrDefault(series, []);
                for (var page = 0; page < pages.Length; page++)
                {
                    if (sheets.Exchanges.TryGetValue(pages[page], out var sheet))
                        offers.AddRange(ReadRows(sheets, sheet, ((int)series, page), Some(sheet.Quest)));
                }
            }

            return new Shop { Id = id, Kind = ShopKind.Catalog, Name = catalog.Name, Quests = Some(catalog.Quest), Offers = offers };
        }

        if (sheets.SealShops.TryGetValue(id, out var seals) && seals.Company is >= 1 and <= 3)
        {
            return new Shop
            {
                Id = id,
                Kind = ShopKind.Seals,
                Company = seals.Company,
                Offers = [.. seals.Rows.Where(x => x is { Item: > 0, Price: > 0 }).Select(x => new Offer
                {
                    ItemId = x.Item,
                    Costs = [new Price(Currencies.Seals[seals.Company - 1], x.Price)],
                    Currency = Currency.CompanySeal,
                    Rank = x.Rank,
                    Page = (x.RankTab, x.KindTab),
                })],
            };
        }

        return null;
    }

    private static List<Offer> ReadRows(ShopSheets sheets, ExchangeSheet sheet, (int, int) page, uint[] quests)
    {
        var offers = new List<Offer>();
        if (sheet.CurrencyUse == CurrencyTest)
            return offers;

        var tomestones = sheets.Tomestones.Values;
        foreach (var row in sheet.Rows)
        {
            var costs = new List<Price>();
            var known = true;
            for (var i = 0; i < row.CostItems.Length; i++)
            {
                if (row.CostAmounts[i] == 0)
                    continue;
                var item = row.CostKinds[i] switch
                {
                    0 => row.CostItems[i],
                    2 => sheets.Tomestones.GetValueOrDefault(row.CostItems[i]),
                    3 => sheets.SpecialCurrency(row.CostItems[i]),
                    _ => 0u,
                };
                known &= item != 0;
                costs.Add(new Price(item != 0 ? item : row.CostItems[i], row.CostAmounts[i]));
            }

            if (costs.Count == 0)
                continue;
            Currency?[] kinds = [.. costs.Select(x => Currencies.Of(x.Item, tomestones)).Distinct()];
            foreach (var (item, amount) in row.Gets)
            {
                if (item == 0 || amount == 0)
                    continue;
                offers.Add(new Offer
                {
                    ItemId = item,
                    Bundle = amount,
                    Costs = costs,
                    Currency = known && kinds.Length == 1 ? kinds[0] : null,
                    IsPriceKnown = known,
                    Quests = [.. quests, .. Some(row.Quest)],
                    Achievement = row.Achievement,
                    Page = page,
                });
            }
        }

        return offers;
    }

    private static uint[] Some(uint quest) => quest == 0 ? [] : [quest];
}
