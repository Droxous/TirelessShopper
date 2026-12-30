using System.Diagnostics;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel.Sheets;
using TirelessShopper.Core;
using SheetItem = Lumina.Excel.Sheets.Item;

namespace TirelessShopper.Game;

/// <summary>Reads vendors, shops, prices and places from the game's files. That takes a while, so it's done in the background.</summary>
internal sealed class ShopData
{
    private const uint Crystals = 59;

    /// <summary>Miscellany, other, seasonal miscellany and currency: tokens, vouchers and the like, but no gear and no materials.</summary>
    private static readonly HashSet<uint> TokenCategories = [61, 63, 85, 100];

    private const int LargestBagStack = 999;

    /// <summary>What a territory is for: cities, fields, trial areas, housing, the Firmament, the Gold Saucer and Cosmic Exploration.</summary>
    private static readonly HashSet<uint> Open = [0, 1, 7, 13, 21, 23, 60];

    /// <summary>Eureka, Bozja and the Occult Crescent. Only the player enters them.</summary>
    private static readonly HashSet<uint> Instances = [41, 48, 61];

    /// <summary>The use of a town.</summary>
    private const uint Town = 0;

    public Market? Market { get; private set; }

    public string? Problem { get; private set; }

    /// <summary>What came out of it, for the problem report.</summary>
    public string Summary { get; private set; } = "still reading";

    public void Load()
    {
        // The game tells which item a special currency is right now, and only on its own thread.
        var special = ReadSpecialCurrencies();
        _ = Task.Run(() =>
        {
            try
            {
                var watch = Stopwatch.StartNew();
                this.Market = Build(special);
                var vendors = this.Market.Shops.SelectMany(x => x.Counters).Select(x => x.VendorId).Distinct().ToList();
                this.Summary = $"{this.Market.Shops.Count} shops, {vendors.Count} vendors, {vendors.Count(this.Market.HasPlace)} with a known place, {watch.ElapsedMilliseconds} ms";
                Svc.Log.Information($"Read {this.Summary}");
            }
            catch (Exception e)
            {
                this.Problem = "The game's shops can't be read. Update Tireless Shopper, or wait for an update after a patch.";
                this.Summary = $"failed: {e.Message}";
                Svc.Log.Error(e, "The game's shops can't be read");
            }
        });
    }

    private static unsafe Dictionary<uint, uint> ReadSpecialCurrencies()
    {
        var manager = CurrencyManager.Instance();
        var found = new Dictionary<uint, uint>();
        for (byte i = 1; i < 32 && manager != null; i++)
        {
            if (manager->GetItemIdBySpecialId(i) is > 0 and var item)
                found[i] = item;
        }

        return found;
    }

    private static Market Build(Dictionary<uint, uint> special)
    {
        var sheets = ReadSheets(special);
        var shops = MarketBuilder.Build(sheets);
        var names = Svc.Data.GetExcelSheet<ENpcResident>();
        var vendors = shops.SelectMany(x => x.Counters).Select(x => x.VendorId).Distinct()
            .ToDictionary(x => x, x => Capitalize(names.GetRowOrDefault(x)?.Singular.ExtractText() ?? ""));
        var currencies = Enum.GetValues<Currency>().SelectMany(x => Currencies.Items(x, sheets.Tomestones.Values)).ToHashSet();
        var wanted = shops.SelectMany(x => x.Offers).SelectMany(x => x.Costs.Select(y => y.Item).Append(x.ItemId)).Concat(currencies).ToHashSet();
        var items = Svc.Data.GetExcelSheet<SheetItem>().Where(x => wanted.Contains(x.RowId) && !x.Name.IsEmpty).Select(x => new ItemInfo(
            x.RowId, x.Name.ExtractText(), x.IsUnique, (int)x.StackSize,
            x.ItemUICategory.RowId == Crystals || x.StackSize > LargestBagStack || currencies.Contains(x.RowId) && x.RowId != 47868,
            TokenCategories.Contains(x.ItemUICategory.RowId) && x.EquipSlotCategory.RowId == 0));
        // Without a name nobody can buy it on purpose.
        List<ItemInfo> named = [.. items];
        return new Market(shops, FindSpots(vendors), named, sheets.Tomestones.Values, vendors);
    }

    private static ShopSheets ReadSheets(Dictionary<uint, uint> special)
    {
        var data = Svc.Data;
        var items = data.GetExcelSheet<SheetItem>();
        var gilRows = data.GetSubrowExcelSheet<GilShopItem>();
        var gil = data.GetExcelSheet<GilShop>().ToDictionary(x => x.RowId, x => (
            x.Name.ExtractText(), x.Quest.RowId, (uint)x.FestivalId,
            gilRows.TryGetRow(x.RowId, out var rows)
                ? rows.Select(y => new GilRow(y.Item.RowId, items.GetRowOrDefault(y.Item.RowId)?.PriceMid ?? 0, y.IsHQ,
                    [.. y.QuestRequired.Select(z => z.RowId)], y.AchievementRequired.RowId)).ToArray()
                : []));

        var exchanges = data.GetExcelSheet<SpecialShop>().ToDictionary(x => x.RowId, x => new ExchangeSheet(
            x.Name.ExtractText(), x.Quest.RowId, x.RequiredFestival.RowId, x.UseCurrencyType,
            [.. x.Item.Where(y => y.ReceiveItems[0].Item.RowId != 0).Select(y => new ExchangeRow(
                [.. y.ReceiveItems.Select(z => (z.Item.RowId, z.ReceiveCount))],
                [.. y.ItemCosts.Select(z => z.ItemCost.RowId)],
                [.. y.ItemCosts.Select(z => z.CurrencyCost)],
                [.. y.ItemCosts.Select(z => (byte)z.CostType)],
                y.Quest.RowId, y.AchievementUnlock.RowId))]));

        var categories = data.GetExcelSheet<InclusionShopCategory>();
        var catalogs = data.GetExcelSheet<InclusionShop>().ToDictionary(x => x.RowId, x => (
            x.ShopName.ExtractText(), x.UnlockQuest.RowId,
            x.Category.Select(y => y.RowId == 0 ? 0 : categories.GetRowOrDefault(y.RowId)?.InclusionShopSeries.RowId ?? 0).ToArray()));

        var tabs = data.GetExcelSheet<GCScripShopCategory>();
        var seals = data.GetSubrowExcelSheet<GCScripShopItem>().SelectMany(x => x)
            .Where(x => tabs.HasRow(x.RowId))
            .ToLookup(x => tabs.GetRow(x.RowId).GrandCompany.RowId, x => new SealRow(
                x.Item.RowId, x.CostGCSeals, (byte)x.RequiredGrandCompanyRank.RowId,
                tabs.GetRow(x.RowId).Tier - 1, tabs.GetRow(x.RowId).SubCategory - 1));

        bool IsShop(uint id) => gil.ContainsKey(id) || exchanges.ContainsKey(id) || catalogs.ContainsKey(id);

        return new ShopSheets
        {
            Vendors = data.GetExcelSheet<ENpcBase>().Select(x => (x.RowId, x.ENpcData.Select(y => y.RowId).ToArray())),
            GilShops = gil,
            Exchanges = exchanges,
            Catalogs = catalogs,
            CatalogSeries = data.GetSubrowExcelSheet<InclusionShopSeries>().ToDictionary(x => x.RowId, x => x.Select(y => y.SpecialShop.RowId).ToArray()),
            SealShops = data.GetExcelSheet<GCShop>().ToDictionary(x => x.RowId, x => ((byte)x.GrandCompany.RowId, seals[x.GrandCompany.RowId].ToArray())),
            Topics = data.GetExcelSheet<TopicSelect>().ToDictionary(x => x.RowId, x => (x.Name.ExtractText(), x.Shop.Select(y => y.RowId).ToArray())),
            Gates = data.GetExcelSheet<PreHandler>().ToDictionary(x => x.RowId, x => (x.Unknown0.ExtractText(), x.Target.RowId, x.UnlockQuest.RowId)),
            Talks = data.GetExcelSheet<CustomTalk>().ToDictionary(x => x.RowId, x => (
                x.MainOption.ExtractText(),
                x.Script.Select(y => y.ScriptArg).Append(x.SpecialLinks.RowId).Where(IsShop).ToArray())),
            FateShops = data.GetExcelSheet<FateShop>().ToDictionary(x => x.RowId, x => x.SpecialShop.Select(y => y.RowId).ToArray()),
            Tomestones = data.GetExcelSheet<TomestonesItem>().Where(x => x.Tomestones.RowId != 0)
                .GroupBy(x => x.Tomestones.RowId).ToDictionary(x => x.Key, x => x.Last().Item.RowId),
            SpecialCurrency = x => special.GetValueOrDefault(x),
        };
    }

    private static List<Spot> FindSpots(Dictionary<uint, string> vendors)
    {
        var spots = new Dictionary<(uint, uint, int, int), Spot>();

        void Add(uint vendor, TerritoryType territory, Vector3 position)
        {
            if (!vendors.TryGetValue(vendor, out var name))
                return;
            // The same place can be listed several times, with tiny differences.
            spots.TryAdd((vendor, territory.RowId, (int)position.X, (int)position.Z), new Spot(
                vendor, name.Length > 0 ? name : $"Vendor {vendor}", territory.RowId, territory.PlaceName.ValueNullable?.Name.ExtractText() ?? "",
                position, Instances.Contains(territory.TerritoryIntendedUse.RowId), territory.TerritoryIntendedUse.RowId == Town));
        }

        foreach (var territory in Svc.Data.GetExcelSheet<TerritoryType>().Where(IsUsable))
        {
            var level = territory.Bg.ExtractText();
            var end = level.LastIndexOf('/');
            if (end < 0)
                continue;
            foreach (var file in new[] { "planevent", "planner", "planlive" })
            {
                foreach (var (vendor, position) in ReadLayout($"bg/{level[..end]}/{file}.lgb"))
                    Add(vendor, territory, position);
            }
        }

        // Some vendors are only listed here.
        var known = spots.Values.Select(x => x.VendorId).ToHashSet();
        foreach (var level in Svc.Data.GetExcelSheet<Level>().Where(x => x.Type == 8 && !known.Contains(x.Object.RowId)))
        {
            if (level.Territory.ValueNullable is { } territory && IsUsable(territory))
                Add(level.Object.RowId, territory, new Vector3(level.X, level.Y, level.Z));
        }

        return [.. spots.Values];
    }

    private static bool IsUsable(TerritoryType territory)
    {
        var use = territory.TerritoryIntendedUse.RowId;
        return territory.RowId != 0 && !territory.PlaceName.Value.Name.IsEmpty &&
            (Instances.Contains(use) || Open.Contains(use) && territory.ContentFinderCondition.RowId == 0);
    }

    private static List<(uint Vendor, Vector3 Position)> ReadLayout(string path)
    {
        var found = new List<(uint, Vector3)>();
        try
        {
            if (!Svc.Data.FileExists(path) || Svc.Data.GetFile<LgbFile>(path) is not { } file)
                return found;
            // Layers of a seasonal event are only there for a few weeks.
            foreach (var thing in file.Layers.Where(x => x.FestivalID == 0).SelectMany(x => x.InstanceObjects))
            {
                if (thing.AssetType != LayerEntryType.EventNPC || thing.Object is not LayerCommon.ENPCInstanceObject npc)
                    continue;
                var at = thing.Transform.Translation;
                found.Add((npc.ParentData.ParentData.BaseId, new Vector3(at.X, at.Y, at.Z)));
            }
        }
        catch (Exception e)
        {
            // One file that can't be read doesn't hide the vendors of all others.
            Svc.Log.Debug(e, $"Can't read {path}");
        }

        return found;
    }

    private static string Capitalize(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
