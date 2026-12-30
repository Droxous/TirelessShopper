using TirelessShopper.Core;
using static TirelessShopper.Core.Tests.FakeWorld;

namespace TirelessShopper.Core.Tests;

public sealed class DeskTests
{
    private const int GilCurrency = (int)Currency.Gil;

    private readonly FakeWorld world = new();
    private readonly Desk desk;

    public DeskTests() => this.desk = this.world.OpenDesk();

    [Fact]
    public void BuysUpToTheTotal()
    {
        this.world.Bags[Potion] = 2;
        var operation = this.Buy(Potion, 5);

        Assert.Equal(OperationState.Succeeded, operation.State);
        Assert.Equal(5, this.world.Owned(Potion));
        Assert.Equal(970, this.world.Balance(Currencies.Gil));
        Assert.True(this.world.IsClosed);
    }

    [Fact]
    public void WaitsForTheMapOfTheZone()
    {
        this.world.NeverArrives = this.world.IsMapBuilding = true;
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        var start = this.world.Now;
        while ((this.world.Now - start).TotalSeconds < 200)
        {
            this.desk.Update();
            this.world.Tick();
        }

        Assert.DoesNotContain(this.world.Log, x => x.Contains("got stuck"));
        this.world.NeverArrives = this.world.IsMapBuilding = false;
        this.world.Finish(this.desk);
        Assert.Equal(OperationState.Succeeded, this.desk.Operations.Find(id)!.State);
    }

    [Fact]
    public void PaysWithNothingElseWhenAskedTo()
    {
        this.desk.MayUseOthers = true;
        Assert.Equal(StartResult.ItemUnavailable, this.desk.Ask("Tireless", GilCurrency, [(Dye, 1)], isExact: true).Result);
        Assert.Equal(StartResult.Started, this.desk.Ask("Tireless", GilCurrency, [(Dye, 1)]).Result);
    }

    [Fact]
    public void FullBagsAreNoReasonToAskAgainSoon()
    {
        this.world.FreeSlots = 0;
        var (result, _, message) = this.desk.Ask("Tireless", GilCurrency, [(Sword, 1)]);
        Assert.Equal(StartResult.ItemUnavailable, result);
        Assert.Contains("room in your bags", message);
    }

    [Fact]
    public void BuysWholeBundles()
    {
        var (_, id, _) = this.desk.Ask("Tireless", (int)Currency.Tomestone, [(Dye, 4)]);
        this.world.Finish(this.desk);

        Assert.Equal(OperationState.Succeeded, this.desk.Operations.Find(id)!.State);
        Assert.Equal(6, this.world.Owned(Dye));
        Assert.Equal(50, this.world.Balance(Poetics));
    }

    [Fact]
    public void BuysGearOneByOne()
    {
        this.Buy(Sword, 3);
        Assert.Equal([1L, 1L, 1L], this.world.Orders.Select(x => x.Purchases));
        Assert.Equal(3, this.world.Owned(Sword));
    }

    [Fact]
    public void NeverBuysMoreThan99AtOnce()
    {
        this.world.Purse[Currencies.Gil] = 100000;
        this.Buy(Potion, 250);
        Assert.Equal([99L, 99L, 52L], this.world.Orders.Select(x => x.Purchases));
        Assert.Equal(250, this.world.Owned(Potion));
    }

    [Fact]
    public void TriesAgainWhenNothingHappened()
    {
        this.world.OrdersIgnored = 1;
        var operation = this.Buy(Potion, 5);
        Assert.Equal(OperationState.Succeeded, operation.State);
        Assert.Equal(5, this.world.Owned(Potion));
        Assert.Equal(2, this.world.Talks);
    }

    /// <summary>The items come after the wait for them is over, but before the bags are counted again.</summary>
    [Fact]
    public void NeverBuysTwiceWhenItemsAreLate()
    {
        this.world.Delay = 11;
        var operation = this.Buy(Potion, 5);
        Assert.Equal(OperationState.Succeeded, operation.State);
        Assert.Equal(5, this.world.Owned(Potion));
        Assert.Single(this.world.Orders);
    }

    [Fact]
    public void NeverPaysTwice()
    {
        this.world.LosesItems = true;
        var operation = this.Buy(Potion, 5);
        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Contains("paid for", operation.Message);
        Assert.Equal(950, this.world.Balance(Currencies.Gil));
        Assert.Single(this.world.Orders);
    }

    [Fact]
    public void GoesToAnotherVendorWhenTheFirstDoesNotSell()
    {
        this.world.OrdersIgnored = 3;
        var operation = this.Buy(Potion, 5);
        Assert.Equal(OperationState.Succeeded, operation.State);
        Assert.Equal(5, this.world.Owned(Potion));
        Assert.Equal([Near, Near, Near, Far], this.world.Orders.Select(x => x.Vendor));
    }

    [Fact]
    public void GoesToAnotherVendorWhenNobodyIsThere()
    {
        this.world.Absent.Add(Near);
        Assert.Equal(OperationState.Succeeded, this.Buy(Potion, 5).State);
        Assert.Equal(Far, Assert.Single(this.world.Orders).Vendor);
    }

    [Fact]
    public void GivesUpQuicklyWhenNoVendorAnswers()
    {
        this.world.Silent.UnionWith([Near, Far]);
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        var seconds = this.world.Finish(this.desk);

        var operation = this.desk.Operations.Find(id)!;
        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Equal("Fay didn't open the shop.", operation.Message);
        Assert.Empty(this.world.Orders);
        Assert.InRange(seconds, 0, 180);
        Assert.True(this.world.IsClosed);
    }

    [Fact]
    public void TellsTirelessWhenThereIsNoWay()
    {
        this.world.Unreachable.UnionWith([Near, Far]);
        var operation = this.Buy(Potion, 5);
        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Contains("route was found", operation.Message);
    }

    [Fact]
    public void GivesUpWhenItGetsStuckOnTheWay()
    {
        this.world.NeverArrives = true;
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        // Tireless itself gives up after two minutes on the same spot, and after 15 minutes at most.
        Assert.InRange(this.world.Finish(this.desk), 0, 600);
        Assert.Contains("got stuck", this.desk.Operations.Find(id)!.Message);
    }

    [Fact]
    public void ManagesWithoutAnAnswerAboutTheQuickestVendor()
    {
        this.world.NavigationIsSilent = true;
        Assert.Equal(OperationState.Succeeded, this.Buy(Potion, 5).State);
        Assert.Equal(Near, Assert.Single(this.world.Orders).Vendor);
    }

    [Fact]
    public void WaitsForAFightButNotForever()
    {
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        this.world.Obstacle = "You are in a fight.";
        Assert.InRange(this.world.Finish(this.desk), 59, 70);
        Assert.Equal("You are in a fight.", this.desk.Operations.Find(id)!.Message);
    }

    [Fact]
    public void DoesNotTakeTheWayFromOthers()
    {
        this.world.IsWayTaken = true;
        var operation = this.Buy(Potion, 5);
        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Contains("someone else", operation.Message);
        Assert.Equal(default, this.world.Position);
    }

    [Fact]
    public void NeverPaysMoreThanPlanned()
    {
        this.world.WrongPrice = 40;
        var operation = this.Buy(Potion, 5);
        Assert.Equal(OperationState.Failed, operation.State);
        Assert.Contains("instead of 10", operation.Message);
        Assert.Empty(this.world.Orders);
    }

    [Fact]
    public void PaysLessWhenTheShopWantsLess()
    {
        this.world.WrongPrice = 5;
        Assert.Equal(OperationState.Succeeded, this.Buy(Potion, 5).State);
        Assert.Equal(975, this.world.Balance(Currencies.Gil));
    }

    [Fact]
    public void TheSameThingForTwoCurrenciesMeansBoth()
    {
        this.world.Shops.Add(Shop(9, Trader, ShopKind.Exchange, new Offer { ItemId = Potion, Costs = [new Price(Poetics, 5)], Currency = Currency.Tomestone }));
        this.world.Rebuild();
        this.world.Bags[Potion] = 2;
        var list = new ShoppingList { IsTotal = false };
        list.Add(Potion, 3, Currency.Tomestone);
        list.Add(Potion, 5, Currency.Gil);
        var plan = Planner.Make(this.world.Market!, this.world, this.world, list.Wants(this.world));
        Assert.Null(this.desk.Start(plan, "You"));
        this.world.Finish(this.desk);
        Assert.Equal(OperationState.Succeeded, this.desk.Operations.Last!.State);
        Assert.Equal((10, 85, 950), (this.world.Owned(Potion), this.world.Balance(Poetics), this.world.Balance(Currencies.Gil)));

        // As totals, the higher number is enough.
        list.IsTotal = true;
        list.Entries[0].Quantity = 12;
        list.Entries[1].Quantity = 11;
        Assert.Equal(2, Planner.Make(this.world.Market!, this.world, this.world, list.Wants(this.world)).ToBuy.Sum(x => x.Gets));
    }

    /// <summary>Tireless stays away from an item for hours when it reads that there is no route.</summary>
    [Fact]
    public void AnInterruptedWayIsNoMissingRoute()
    {
        this.world.Unreachable.UnionWith([Near, Far]);
        this.world.NavigationIsSilent = true;
        this.world.HasNoWay = false;
        Assert.DoesNotContain("route was found", this.Buy(Potion, 5).Message);
    }

    [Fact]
    public void AnErrorStillClosesTheShop()
    {
        this.world.ClosesLate = 3;
        this.world.Error = new InvalidOperationException("Broken");
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        Assert.Throws<InvalidOperationException>(() => this.world.Finish(this.desk));
        this.world.Finish(this.desk);
        Assert.True(this.world.IsClosed);
        Assert.Equal(OperationState.Failed, this.desk.Operations.Find(id)!.State);
    }

    [Fact]
    public void BuysSeveralThingsWithAsFewStopsAsPossible()
    {
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5), (Ether, 2)]);
        this.world.Finish(this.desk);
        Assert.Equal(OperationState.Succeeded, this.desk.Operations.Find(id)!.State);
        Assert.All(this.world.Orders, x => Assert.Equal(Far, x.Vendor));
        Assert.Equal(1, this.world.Talks);
    }

    /// <summary>One in the wild sells both, and two people in town sell one each.</summary>
    [Fact]
    public void TwoVendorsInATownAreAsGoodAsOneInTheWild()
    {
        const uint second = 4;
        this.world.Shops.Add(FakeWorld.Shop(503, second, FakeWorld.Gil(Ether, 20)));
        this.world.Spots.Add(new Spot(second, "Sue", 10, "Town", new System.Numerics.Vector3(20, 0, 0)));
        this.world.Rebuild();
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5), (Ether, 2)]);
        this.world.Finish(this.desk);
        Assert.Equal(OperationState.Succeeded, this.desk.Operations.Find(id)!.State);
        Assert.Equal([Near, second], this.world.Orders.Select(x => x.Vendor).Order());
    }

    [Fact]
    public void WhatNobodyHasToHaveIsBoughtAsFarAsPossible()
    {
        Assert.Equal(StartResult.ItemUnavailable, this.desk.Ask("Tireless", GilCurrency, [(Dye, 1), (Potion, 5)]).Result);
        Assert.Equal(StartResult.Started, this.desk.Ask("Tireless", GilCurrency, [(Dye, 1), (Potion, 5)], isExact: true).Result);
        this.world.Finish(this.desk);
        Assert.Equal(5, this.world.Owned(Potion));
    }

    [Fact]
    public void OneThingThatFailsDoesNotKeepTheOthersFromBeingBought()
    {
        this.world.Absent.Add(Trader);
        var plan = Planner.Make(this.world.Market!, this.world, this.world, [new Want(Dye, 3), new Want(Potion, 5)]);
        Assert.Null(this.desk.Start(plan, "You"));
        this.world.Finish(this.desk);
        Assert.Equal(OperationState.Failed, this.desk.Operations.Last!.State);
        Assert.Equal("Tom isn't there.", this.desk.Operations.Last.Message);
        Assert.Equal(5, this.world.Owned(Potion));
    }

    [Fact]
    public void CancelStopsAndCloses()
    {
        var finished = new List<Operation>();
        this.desk.Operations.Finished += finished.Add;
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        for (var i = 0; i < 40; i++)
        {
            this.desk.Update();
            this.world.Tick();
        }

        Assert.True(this.world.IsWalking);
        Assert.False(this.desk.Cancel(Guid.NewGuid()));
        Assert.True(this.desk.Cancel(id));
        Assert.True(this.desk.Cancel(id));
        Assert.False(this.world.IsWalking);
        Assert.Equal(OperationState.CancellationRequested, this.desk.Operations.Find(id)!.State);
        this.world.Finish(this.desk);

        Assert.Equal(OperationState.Cancelled, Assert.Single(finished).State);
        Assert.False(this.desk.Cancel(id));
        Assert.Empty(this.world.Orders);
    }

    [Fact]
    public void AWindowThatDoesNotCloseDoesNotHoldItUp()
    {
        this.world.NeverCloses = true;
        var (_, _, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        Assert.InRange(this.world.Finish(this.desk), 0, 60);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IsOnlyOverWhenTheShopIsClosed(bool isPaidOnly)
    {
        this.world.LosesItems = isPaidOnly;
        this.world.ClosesLate = 5;
        this.desk.Operations.Finished += _ => Assert.True(this.world.IsClosed);
        var operation = this.Buy(Potion, 5);
        Assert.Equal(isPaidOnly ? OperationState.Failed : OperationState.Succeeded, operation.State);
        Assert.True(this.world.IsClosed);
    }

    [Fact]
    public void ResultsStayReadable()
    {
        var first = this.Buy(Potion, 1);
        this.Buy(Potion, 2);
        Assert.Equal(OperationState.Succeeded, this.desk.Operations.Find(first.Id)!.State);
        Assert.Null(this.desk.Operations.Find(Guid.NewGuid()));
    }

    [Theory]
    [InlineData("Tireless", 99, Potion, 1, StartResult.InvalidCurrency)]
    [InlineData("Tireless", -2, Potion, 1, StartResult.InvalidCurrency)]
    [InlineData("Tireless", GilCurrency, Potion, 0, StartResult.InvalidQuantity)]
    [InlineData("Tireless", GilCurrency, 0, 1, StartResult.InvalidQuantity)]
    [InlineData("Tireless", GilCurrency, 999, 1, StartResult.ItemUnavailable)]
    [InlineData("Tireless", GilCurrency, Dye, 1, StartResult.ItemUnavailable)]
    [InlineData("Tireless", GilCurrency, Potion, 101, StartResult.BelowCurrencyThreshold)]
    [InlineData("Other", GilCurrency, Potion, 1, StartResult.NotAllowed)]
    [InlineData(null, GilCurrency, Potion, 1, StartResult.NotAllowed)]
    public void RefusesAtOnce(string? plugin, int currency, uint item, uint quantity, StartResult expected)
    {
        var (result, id, message) = this.desk.Ask(plugin, currency, [(item, quantity)]);
        Assert.Equal(expected, result);
        Assert.Equal(Guid.Empty, id);
        Assert.NotEmpty(message);
        Assert.False(this.desk.IsBusy);
    }

    [Fact]
    public void RefusesWhatIsOwnedEmptyOrTooEarly()
    {
        Assert.Equal(StartResult.EmptyList, this.desk.Ask("Tireless", GilCurrency, []).Result);
        Assert.Equal(StartResult.EmptyList, this.desk.Ask("Tireless", GilCurrency, null).Result);
        this.world.Bags[Potion] = 5;
        Assert.Equal(StartResult.EmptyList, this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]).Result);
        this.world.IsLoading = true;
        Assert.Equal(StartResult.NotReady, this.desk.Ask("Tireless", GilCurrency, [(Potion, 6)]).Result);
        this.world.IsLoading = false;
        this.world.Problem = "You are in a duty.";
        Assert.Equal(StartResult.NotReady, this.desk.Ask("Tireless", GilCurrency, [(Potion, 6)]).Result);
        this.world.Market = null;
        Assert.Equal(StartResult.NotReady, this.desk.Ask("Tireless", GilCurrency, [(Potion, 6)]).Result);
        this.world.IsLoggedIn = false;
        Assert.Equal(StartResult.NotLoggedIn, this.desk.Ask("Tireless", GilCurrency, [(Potion, 6)]).Result);
    }

    [Fact]
    public void GearForTokensWhenItIsNotSoldForGil()
    {
        this.world.Shops.Add(Shop(9, Trader, ShopKind.Exchange, new Offer { ItemId = Ring, Costs = [new Price(Book, 4)] }));
        this.world.Shops.RemoveAll(x => x.Id == 500);
        this.world.Rebuild();
        this.world.Purse[Book] = 6;
        Assert.Equal(StartResult.ItemUnavailable, this.desk.Ask("Tireless", GilCurrency, [(Ring, 1)], Near).Result);

        this.desk.MayUseOthers = true;
        Assert.Equal(OperationState.Succeeded, this.Buy(Ring, 1).State);
        Assert.Equal((1, 2, 1000), (this.world.Owned(Ring), this.world.Balance(Book), this.world.Balance(Currencies.Gil)));
        Assert.Contains(this.world.Log, x => x.Contains("Ring is paid with 4 Book"));
    }

    [Fact]
    public void ARequestCanLeaveTheCurrencyOpen()
    {
        var (result, _, _) = this.desk.Ask("Tireless", Desk.AnyCurrency, [(Dye, 3)]);
        Assert.Equal(StartResult.Started, result);
        this.world.Finish(this.desk);
        Assert.Equal(75, this.world.Balance(Poetics));
    }

    [Fact]
    public void RefusesASecondRequest()
    {
        this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        Assert.Equal(StartResult.Busy, this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]).Result);
    }

    [Fact]
    public void OnlyUsesTheVendorThatWasAskedFor()
    {
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)], Far);
        this.world.Finish(this.desk);
        Assert.Equal(OperationState.Succeeded, this.desk.Operations.Find(id)!.State);
        Assert.Equal(Far, Assert.Single(this.world.Orders).Vendor);
        Assert.Equal(StartResult.ItemUnavailable, this.desk.Ask("Tireless", GilCurrency, [(Potion, 9)], Trader).Result);
    }

    [Fact]
    public void OthersNeedPermission()
    {
        var callers = new Callers();
        var strict = this.world.OpenDesk(callers);
        Assert.Equal(StartResult.NotAllowed, strict.Ask("Other", GilCurrency, [(Potion, 1)]).Result);
        Assert.Contains("Other", callers.Refused);
        callers.Allow("Other");
        Assert.Empty(callers.Refused);
        Assert.Equal(StartResult.Started, strict.Ask("Other", GilCurrency, [(Potion, 1)]).Result);
    }

    [Fact]
    public void TheOtherTirelessPluginsNeedNone()
    {
        var callers = new Callers();
        Assert.True(callers.Check("Tireless"));
        Assert.True(callers.Check("TirelessDuty"));
        callers.Forbid("TirelessDuty");
        Assert.Equal(StartResult.NotAllowed, this.world.OpenDesk(callers).Ask("TirelessDuty", ListOf((Potion, 5))).Result);
    }

    [Fact]
    public void StartsAListForAnotherPlugin()
    {
        this.world.Bags[Potion] = 2;
        var (result, id, _) = this.desk.Ask("TirelessDuty", ListOf((Potion, 5), (uint.MaxValue, 1)));
        Assert.Equal(StartResult.Started, result);
        this.world.Finish(this.desk);
        Assert.True(this.desk.Operations.Find(id)!.IsOver);
        Assert.Equal(5, this.world.Owned(Potion));
    }

    [Fact]
    public void SaysWhyAListDoesNotStart()
    {
        Assert.Equal(StartResult.ListNotFound, this.desk.Ask("TirelessDuty", null).Result);
        Assert.Equal(StartResult.EmptyList, this.desk.Ask("TirelessDuty", ListOf()).Result);
        Assert.Equal(StartResult.ItemUnavailable, this.desk.Ask("TirelessDuty", ListOf((uint.MaxValue, 1))).Result);
        this.world.Bags[Potion] = 5;
        Assert.Equal(StartResult.EmptyList, this.desk.Ask("TirelessDuty", ListOf((Potion, 5))).Result);
        this.world.Purse[Currencies.Gil] = 0;
        Assert.Equal(StartResult.BelowCurrencyThreshold, this.desk.Ask("TirelessDuty", ListOf((Potion, 9))).Result);
        Assert.False(this.desk.IsBusy);
    }

    [Fact]
    public void AStoppedTripClosesTheShopWhenAFightBegins()
    {
        this.world.ClosesLate = 5;
        this.world.Silent.Add(Near);
        var (_, id, _) = this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)], Near);
        while (this.world.Menu is null)
        {
            this.desk.Update();
            this.world.Tick();
        }

        this.world.Obstacle = "You are in a fight.";
        this.world.Finish(this.desk);
        Assert.True(this.world.IsClosed);
        Assert.Equal(OperationState.Failed, this.desk.Operations.Find(id)!.State);
    }

    [Fact]
    public async Task FindsTheQuickestVendor()
    {
        var token = CancellationToken.None;
        Assert.Equal(Near, (await this.desk.FindQuickest(new Want(Potion, 1), null, token))!.Spot.VendorId);
        this.world.Unreachable.Add(Near);
        Assert.Equal(Far, (await this.desk.FindQuickest(new Want(Potion, 1), null, token))!.Spot.VendorId);
        this.world.Unreachable.Add(Far);
        Assert.Null(await this.desk.FindQuickest(new Want(Potion, 1), null, token));
        Assert.Null(await this.desk.FindQuickest(new Want(999, 1), null, token));
        Assert.Null(await this.desk.FindQuickest(new Want(Dye, 1), Currencies.Gil, token));
        Assert.Equal(Trader, (await this.desk.FindQuickest(new Want(Dye, 1), Poetics, token))!.Spot.VendorId);
    }

    [Fact]
    public void AbortEndsItAtOnce()
    {
        this.world.OrdersIgnored = 1;
        this.world.ClosesLate = 5;
        this.desk.Ask("Tireless", GilCurrency, [(Potion, 5)]);
        while (this.world.Orders.Count == 0)
        {
            this.desk.Update();
            this.world.Tick();
        }

        this.desk.Abort("Logged out.");
        Assert.False(this.desk.IsBusy);
        Assert.True(this.world.IsClosed);
        Assert.Equal(OperationState.Failed, this.desk.Operations.Last!.State);
    }

    private static ShoppingList ListOf(params (uint Item, int Quantity)[] entries) =>
        new() { Name = "Test", Entries = [.. entries.Select(x => new ListEntry { ItemId = x.Item, Quantity = x.Quantity })] };

    private Operation Buy(uint item, uint total)
    {
        var (result, id, message) = this.desk.Ask("Tireless", GilCurrency, [(item, total)]);
        Assert.True(result == StartResult.Started, message);
        this.world.Finish(this.desk);
        return this.desk.Operations.Find(id)!;
    }
}
