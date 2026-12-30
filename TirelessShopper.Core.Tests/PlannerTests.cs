using TirelessShopper.Core;
using static TirelessShopper.Core.Tests.FakeWorld;

namespace TirelessShopper.Core.Tests;

public sealed class PlannerTests
{
    private readonly FakeWorld world = new();

    [Fact]
    public void KeepsTheMinimum()
    {
        this.world.Kept[Currencies.Gil] = 960;
        var line = this.Plan(new Want(Potion, 10));
        Assert.Equal((Obstacle.Money, 4L), (line.Obstacle, line.Purchases));
        Assert.Equal("Insufficient Gil for Potion. Need 100, have 1000, and you want to keep 960.", line.Problem);
    }

    [Fact]
    public void RespectsTheLimitOfATrip()
    {
        this.world.TripLimits[Currencies.Gil] = 50;
        var line = this.Plan(new Want(Potion, 10));
        Assert.Equal((Obstacle.Money, 5L), (line.Obstacle, line.Purchases));
        Assert.Contains("only spend 50", line.Problem);
    }

    [Fact]
    public void EverythingTogetherStaysWithinTheLimits()
    {
        this.world.TripLimits[Currencies.Gil] = 100;
        var plan = Planner.Make(this.world.Market!, this.world, this.world, [new Want(Potion, 8), new Want(Ether, 8)]);
        Assert.Equal([8L, 1L], plan.Lines.Select(x => x.Purchases));
        Assert.Equal(new Price(Currencies.Gil, 100), Assert.Single(plan.Costs));
    }

    [Fact]
    public void TirelessRecognizesWhenThereIsTooLittleGil()
    {
        this.world.Purse[Currencies.Gil] = 0;
        Assert.Contains("Insufficient Gil", this.Plan(new Want(Potion, 1)).Problem);
    }

    [Fact]
    public void UniqueItemsAreBoughtOnce()
    {
        Assert.Equal(1, this.Plan(new Want(Ring, 5)).Purchases);
        this.world.Bags[Ring] = 1;
        Assert.Equal(Obstacle.Owned, this.Plan(new Want(Ring, 5)).Obstacle);
    }

    [Fact]
    public void NeedsRoom()
    {
        this.world.FreeSlots = 2;
        Assert.Equal((Obstacle.Room, 2L), (this.Plan(new Want(Sword, 3)).Obstacle, this.Plan(new Want(Sword, 3)).Purchases));
        this.world.FreeSlots = 0;
        Assert.Equal(0, this.Plan(new Want(Potion, 3)).Purchases);
        // They fit onto the stack that is there.
        this.world.Bags[Potion] = 1;
        Assert.Equal(2, this.Plan(new Want(Potion, 3)).Purchases);
    }

    [Fact]
    public void RoomIsSharedByTheWholeList()
    {
        this.world.FreeSlots = 1;
        var plan = Planner.Make(this.world.Market!, this.world, this.world, [new Want(Sword, 1), new Want(Potion, 3)]);
        Assert.Equal([1L, 0L], plan.Lines.Select(x => x.Purchases));
    }

    [Fact]
    public void TheSameItemTwiceMeansTheHigherNumber()
    {
        var plan = Planner.Make(this.world.Market!, this.world, this.world, [new Want(Potion, 3), new Want(Potion, 5)]);
        Assert.Equal(5, Assert.Single(plan.Lines).Purchases);
    }

    [Fact]
    public void TellsWhichQuestIsMissing()
    {
        this.world.Shops.Clear();
        var shop = new Shop { Id = 9, Kind = ShopKind.Gil, Quests = [77], Offers = [Gil(Potion, 10)] };
        shop.Counters.Add(new Counter(Near, [], []));
        this.world.Shops.Add(shop);
        this.world.Rebuild();
        var line = this.Plan(new Want(Potion, 1));
        Assert.Equal(Obstacle.Locked, line.Obstacle);
        Assert.Contains("Quest 77", line.Problem);
        this.world.Quests.Add(77);
        Assert.True(this.Plan(new Want(Potion, 1)).IsComplete);
    }

    [Fact]
    public void SealsNeedTheRightCompanyAndRank()
    {
        var shop = new Shop
        {
            Id = 9, Kind = ShopKind.Seals, Company = 2,
            Offers = [new Offer { ItemId = Ether, Costs = [new Price(21, 5)], Currency = Currency.CompanySeal, Rank = 6 }],
        };
        shop.Counters.Add(new Counter(Near, [], []));
        this.world.Shops.Add(shop);
        this.world.Rebuild();
        this.world.Purse[21] = 100;
        var want = new Want(Ether, 1, Currency.CompanySeal);
        Assert.Contains("Another Grand Company", this.Plan(want).Problem);
        this.world.Company = 2;
        Assert.Contains("rank", this.Plan(want).Problem);
        this.world.CompanyRank = 6;
        Assert.True(this.Plan(want).IsComplete);
    }

    [Fact]
    public void PlacesThatOnlyThePlayerEntersCountOnlyThere()
    {
        this.world.Spots.Add(new Spot(8, "Ann", 1252, "South Horn", default, true));
        this.world.Shops.Add(Shop(9, 8, ShopKind.Exchange, new Offer { ItemId = 200, Costs = [new Price(45043, 5)], Currency = Currency.OccultCrescent }));
        this.world.Purse[45043] = 100;
        this.world.Rebuild();
        var line = this.Plan(new Want(200, 1));
        Assert.Equal(Obstacle.Elsewhere, line.Obstacle);
        Assert.Contains("South Horn", line.Problem);
        this.world.Territory = 1252;
        Assert.True(this.Plan(new Want(200, 1)).IsComplete);
    }

    [Fact]
    public void NeverGivesAwayGearOrMaterials()
    {
        this.world.Shops.Add(Shop(9, Near, ShopKind.Exchange,
            new Offer { ItemId = 200, Costs = [new Price(Potion, 5)] },
            new Offer { ItemId = 200, Costs = [new Price(Book, 1), new Price(Sword, 1)] },
            new Offer { ItemId = 200, Costs = [new Price(Book, 1)], IsPriceKnown = false }));
        this.world.Rebuild();
        this.world.Purse[Book] = this.world.Purse[Sword] = this.world.Purse[Potion] = 50;
        Assert.Contains("only traded for gear or materials", this.Plan(new Want(200, 1)).Problem);
        Assert.DoesNotContain(this.world.Market!.Goods, x => x.Id == 200);
    }

    [Fact]
    public void TokensPayWhenNoCurrencyIsNamed()
    {
        this.world.Shops.Add(Shop(9, Near, ShopKind.Exchange, new Offer { ItemId = 200, Costs = [new Price(Book, 4), new Price(Poetics, 10)] }));
        this.world.Rebuild();
        Assert.Contains("Insufficient Book", this.Plan(new Want(200, 1)).Problem);
        this.world.Purse[Book] = 9;
        Assert.Equal(2, this.Plan(new Want(200, 2)).Purchases);
        this.world.Kept[Book] = 2;
        Assert.Equal(1, this.Plan(new Want(200, 2)).Purchases);
        Assert.Equal(Obstacle.NotSold, this.Plan(new Want(200, 1, Currency.Gil)).Obstacle);
        Assert.Equal([Book], this.world.Market!.Tokens.Select(x => x.Id));
    }

    [Fact]
    public void AnotherCurrencyHelpsOutWhenItMay()
    {
        this.world.Shops.Add(Shop(9, Near, ShopKind.Exchange,
            new Offer { ItemId = Ether, Costs = [new Price(Book, 1)] },
            new Offer { ItemId = Ether, Costs = [new Price(Poetics, 30)], Currency = Currency.Tomestone }));
        this.world.Rebuild();
        this.world.Purse[Book] = 5;
        var want = new Want(Ether, 2, Currency.Gil, Far, true);
        Assert.Equal(Currency.Gil, this.Plan(want).Offer!.Currency);

        this.world.Purse[Currencies.Gil] = 30;
        Assert.Equal(Obstacle.Money, this.Plan(want with { IsFlexible = false }).Obstacle);
        Assert.Equal(Currency.Tomestone, this.Plan(want).Offer!.Currency);

        // Tokens are the last resort.
        this.world.Kept[Poetics] = 90;
        Assert.Equal(new Price(Book, 1), this.Plan(want).Offer!.Costs[0]);

        // When nothing works, the answer is about what was asked for.
        this.world.Purse[Book] = 1;
        Assert.Contains("Insufficient Gil", this.Plan(want).Problem);
    }

    [Fact]
    public void TheCurrencyThatWasAskedForComesFirstAtOtherVendorsToo()
    {
        this.world.Shops.Add(Shop(9, Near, ShopKind.Exchange, new Offer { ItemId = Potion, Costs = [new Price(Poetics, 1)], Currency = Currency.Tomestone }));
        this.world.Rebuild();
        Assert.Equal(Currency.Tomestone, this.Plan(new Want(Potion, 2, Currency.Tomestone, Far, true)).Offer!.Currency);
    }

    [Fact]
    public void AVendorWithoutAPlaceIsFoundUnderAnotherNumber()
    {
        var shop = this.world.Shops[0];
        shop.Counters.Add(new Counter(90, [], []));
        this.world.Market = new Market(this.world.Shops, this.world.Spots, [], [], new Dictionary<uint, string> { [90] = "Nia", [Near] = "Nia" });
        var line = this.Plan(new Want(Potion, 1, Currency.Gil, 90));
        Assert.Equal(Near, Assert.Single(line.Places).Spot.VendorId);
        this.world.Market = new Market(this.world.Shops, this.world.Spots, [], [], new Dictionary<uint, string> { [90] = "Someone", [Near] = "Nia" });
        Assert.Equal(Obstacle.NotSold, this.Plan(new Want(Potion, 1, Currency.Gil, 90)).Obstacle);
    }

    [Fact]
    public void TakesTheCheaperDealThatIsAffordable()
    {
        this.world.Shops.Add(Shop(9, Near, ShopKind.Exchange, new Offer { ItemId = Ether, Costs = [new Price(Poetics, 1)], Currency = Currency.Tomestone }));
        this.world.Rebuild();
        Assert.Equal(Currency.Gil, this.Plan(new Want(Ether, 2)).Offer!.Currency);
        this.world.Purse[Currencies.Gil] = 0;
        Assert.Equal(Currency.Tomestone, this.Plan(new Want(Ether, 2)).Offer!.Currency);
    }

    [Fact]
    public void AListCanMeanTotalsOrMore()
    {
        this.world.Bags[Potion] = 3;
        var list = new ShoppingList { Entries = [new ListEntry { ItemId = Potion, Quantity = 5 }] };
        Assert.Equal(5, Assert.Single(list.Wants(this.world)).Total);
        list.IsTotal = false;
        Assert.Equal(8, Assert.Single(list.Wants(this.world)).Total);
        list.Add(Potion, 2, null);
        Assert.Equal(7, Assert.Single(list.Entries).Quantity);
    }

    [Fact]
    public void ThePreviewShowsTheStopsInOrder()
    {
        var plan = Planner.Make(this.world.Market!, this.world, this.world, [new Want(Dye, 3), new Want(Potion, 1), new Want(Ether, 1), new Want(Sword, 1)]);
        var stops = Route.Preview(plan, this.world.Territory, this.world.Position);
        // Potion and Sword first, because that is most for one stop.
        Assert.Equal([Near, Trader, Far], stops.Select(x => x.Spot.VendorId));
        Assert.Equal(["Potion", "Sword"], stops[0].Lines.Select(x => x.Name));
    }

    private PlanLine Plan(Want want) => Assert.Single(Planner.Make(this.world.Market!, this.world, this.world, [want]).Lines);
}
