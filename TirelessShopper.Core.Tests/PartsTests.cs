using System.Numerics;
using TirelessShopper.Core;

namespace TirelessShopper.Core.Tests;

public sealed class PartsTests
{
    [Theory]
    [InlineData(5, 950, false, Verdict.Arrived)]
    [InlineData(0, 1000, false, Verdict.Waiting)]
    [InlineData(0, 950, false, Verdict.Waiting)]
    [InlineData(0, 1000, true, Verdict.Nothing)]
    [InlineData(0, 950, true, Verdict.PaidOnly)]
    [InlineData(3, 970, true, Verdict.Partly)]
    public void TheBagsDecide(long items, long balance, bool isOver, Verdict expected) =>
        Assert.Equal(expected, BuyCheck.Judge(new Count(0, 1000), new Count(items, balance), 5, isOver));

    [Fact]
    public void FindsTheEntryOfAMenu()
    {
        string[] shown = ["Purchase Weapons", "Purchase Tools.", "Cancel"];
        Assert.Equal(1, MenuGuide.Pick(shown, [new MenuStep(1, "purchase tools", 0)], new HashSet<int>()));
        // Without a name the place counts, but never the entry that leaves.
        Assert.Equal(0, MenuGuide.Pick(shown, [new MenuStep(1, "", 0)], new HashSet<int>()));
        Assert.Equal(-1, MenuGuide.Pick(shown, [new MenuStep(1, "", 2)], new HashSet<int>()));
        Assert.Equal(-1, MenuGuide.Pick(shown, [new MenuStep(1, "", 0)], new HashSet<int> { 0 }));
        Assert.Equal(1, MenuGuide.Pick(shown, [new MenuStep(1, "", 0, true)], new HashSet<int> { 0 }));
        Assert.Equal(-1, MenuGuide.Pick(shown, [new MenuStep(1, "", 0, true)], new HashSet<int> { 0, 1 }));
        Assert.Equal(-1, MenuGuide.Pick(shown, [], new HashSet<int>()));
    }

    [Fact]
    public void GuessesTheNearestVendor()
    {
        Spot[] spots = [new(1, "", 5, "", default), new(2, "", 9, "", new Vector3(50, 0, 0)), new(3, "", 9, "", new Vector3(10, 0, 0))];
        Assert.Equal(2, Route.Guess(spots, 9, default));
        Assert.Equal(0, Route.Guess(spots, 1, default));
        Assert.Equal(3, Route.Guess([.. spots, new(4, "", 70, "", default, IsTown: true)], 1, default));
    }

    [Fact]
    public void ReadsTheSheets()
    {
        var sheets = new ShopSheets
        {
            Vendors = [(1, [262144, 0, 3276800]), (2, [720896]), (3, [721619]), (4, [3538944])],
            GilShops = { [262144] = ("Goods", 0, 0, [new GilRow(10, 5, false, [0, 7], 0)]) },
            Exchanges =
            {
                [1769472] = new ExchangeSheet("Trade", 0, 0, 16, [new ExchangeRow([(11, 2), (0, 0)], [1, 0, 0], [30, 0, 0], [2, 0, 0], 0, 0)]),
                [1769473] = new ExchangeSheet("", 0, 0, 4, [new ExchangeRow([(12, 1)], [26807, 10, 0], [30, 1, 0], [0, 0, 0], 0, 0)]),
                [1769474] = new ExchangeSheet("", 0, 0, 5, [new ExchangeRow([(13, 1)], [29, 0, 0], [30, 0, 0], [0, 0, 0], 0, 0)]),
                [1769475] = new ExchangeSheet("", 0, 0, 16, [new ExchangeRow([(14, 1)], [2, 0, 0], [30, 0, 0], [3, 0, 0], 0, 0)]),
            },
            Topics = { [3276800] = ("Menu", [0, 1769472, 1769474]) },
            Talks = { [720896] = ("", [1769473, 1769472]), [721619] = ("", []) },
            FateShops = { [3] = [1769473, 1769473] },
            Gates = { [3538944] = ("Scrips", 3801088, 66) },
            Catalogs = { [3801088] = ("", 0, [40, 0]) },
            CatalogSeries = { [40] = [1769472, 1769475] },
            Tomestones = { [1] = 28 },
            SpecialCurrency = x => x == 2 ? 33913u : 0,
        };
        var shops = MarketBuilder.Build(sheets).ToDictionary(x => x.Id);

        Assert.Equal([262144u, 1769472u, 1769473u, 3801088u], shops.Keys.Order());
        Assert.Equal([7u], shops[262144].Offers[0].Quests);

        var trade = shops[1769472];
        Assert.Equal((2u, Currency.Tomestone, new Price(28, 30)), (trade.Offers[0].Bundle, trade.Offers[0].Currency, trade.Offers[0].Costs[0]));
        Assert.Equal([1u, 2u], trade.Counters.Select(x => x.VendorId));
        // Up to the first empty handler there is one entry before the menu, and in the menu it is the first.
        Assert.Equal([(3276800u, 1), (1769472u, 0)], trade.Counters[0].Path.Select(x => (x.Handler, x.Index)));

        // Costs a gemstone and an item.
        Assert.Null(shops[1769473].Offers[0].Currency);
        Assert.Equal([2u, 3u], shops[1769473].Counters.Select(x => x.VendorId));

        var catalog = shops[3801088];
        Assert.Equal([(40, 0), (40, 1)], catalog.Offers.Select(x => x.Page));
        Assert.Equal(Currency.Scrip, catalog.Offers[1].Currency);
        Assert.Equal([66u], catalog.Counters[0].Quests);
        Assert.Equal("Scrips", catalog.Counters[0].Path[0].Name);
    }

    [Fact]
    public void EveryCurrencyHasItems()
    {
        uint[] tomestones = [28, 48];
        foreach (var currency in Enum.GetValues<Currency>())
        {
            var items = Currencies.Items(currency, tomestones);
            Assert.NotEmpty(items);
            Assert.All(items, x => Assert.Equal(currency, Currencies.Of(x, tomestones)));
        }
    }

    [Fact]
    public void TheDiarySurvivesADamagedLine()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{\"Time\":\n");
            new Diary(file).Add(new DiaryEntry(DateTime.UnixEpoch, 1, "Potion", 5, [new DiaryPrice("Gil", 1, 50)], "Nia", "Town", "You"));
            var entry = Assert.Single(new Diary(file).Entries);
            Assert.Equal(("Potion", 5L, 50u), (entry.Item, entry.Count, entry.Paid[0].Amount));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void RemembersOnlyTheLastResults()
    {
        var operations = new Operations();
        Guid[] ids = [.. Enumerable.Range(0, 120).Select(_ =>
        {
            var id = operations.Begin("Tireless", 1);
            operations.End(OperationState.Succeeded, "");
            return id;
        })];
        Assert.Null(operations.Find(ids[0]));
        Assert.NotNull(operations.Find(ids[^1]));
    }
}
