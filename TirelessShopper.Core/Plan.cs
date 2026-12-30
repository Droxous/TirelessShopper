namespace TirelessShopper.Core;

/// <param name="Total">How many to own afterwards.</param>
/// <param name="Currency">Null for whatever pays for it, tokens too.</param>
/// <param name="Vendor">Only from this one.</param>
/// <param name="IsFlexible">When that doesn't work, any currency and vendor will do.</param>
public sealed record Want(uint ItemId, long Total, Currency? Currency = null, uint? Vendor = null, bool IsFlexible = false);

/// <summary>What the player wants to be left with, by the item that is the currency.</summary>
public interface ILimits
{
    long Keep(uint currencyItem);

    /// <summary>The most to spend on one trip, or null.</summary>
    long? PerTrip(uint currencyItem);
}

public enum Obstacle
{
    None,

    /// <summary>There are enough already.</summary>
    Owned,
    NotSold,
    Locked,

    /// <summary>It is sold in a place that only the player can enter.</summary>
    Elsewhere,
    Money,
    Room,
}

/// <summary>One thing to buy.</summary>
public sealed class PlanLine
{
    public required Want Want { get; init; }

    public required string Name { get; init; }

    public Obstacle Obstacle { get; init; }

    /// <summary>Why it isn't bought, or not in full.</summary>
    public string? Problem { get; init; }

    /// <summary>How often to buy it, each time a bundle.</summary>
    public long Purchases { get; init; }

    /// <summary>How many to own when all lines with this item are done. That can be a few more than wanted, because of the bundles.</summary>
    public long Goal { get; internal set; }

    public long Gets { get; init; }

    public IReadOnlyList<Price> Costs { get; init; } = [];

    /// <summary>All places with this price.</summary>
    public IReadOnlyList<Place> Places { get; init; } = [];

    public Offer? Offer => this.Places.Count > 0 ? this.Places[0].Offer : null;

    public bool IsComplete => this.Obstacle == Obstacle.None;
}

public sealed record Plan(IReadOnlyList<PlanLine> Lines)
{
    public IEnumerable<PlanLine> ToBuy => this.Lines.Where(x => x.Purchases > 0);

    public IEnumerable<PlanLine> Problems => this.Lines.Where(x => x.Obstacle is not Obstacle.None and not Obstacle.Owned);

    /// <summary>What everything together costs.</summary>
    public IReadOnlyList<Price> Costs =>
        [.. this.ToBuy.SelectMany(x => x.Costs.Select(y => (y.Item, Sum: y.Amount * x.Purchases))).GroupBy(x => x.Item)
            .Select(x => new Price(x.Key, (uint)Math.Min(x.Sum(y => y.Sum), uint.MaxValue)))];
}

/// <summary>Works out what to buy, how many, and what for.</summary>
public sealed class Planner(Market market, ICharacter character, ILimits limits)
{
    private readonly Dictionary<uint, long> spent = [];
    private readonly Dictionary<uint, long> planned = [];
    private int slotsTaken;

    public static Plan Make(Market market, ICharacter character, ILimits limits, IEnumerable<Want> wants)
    {
        var planner = new Planner(market, character, limits);
        // The same item twice means the higher number, not both.
        List<PlanLine> lines = [.. wants.GroupBy(x => (x.ItemId, x.Currency, x.Vendor)).Select(x => x.MaxBy(y => y.Total)!).Select(planner.Add)];
        foreach (var same in lines.Where(x => x.Purchases > 0).GroupBy(x => x.Want.ItemId))
        {
            var goal = same.Max(x => x.Goal);
            foreach (var line in same)
                line.Goal = goal;
        }

        return new Plan(lines);
    }

    /// <summary>How much of a currency can be spent, after what this trip has spent before.</summary>
    public static long Spendable(uint currencyItem, long balance, long spentOnTrip, ILimits limits)
    {
        var free = balance - limits.Keep(currencyItem);
        if (limits.PerTrip(currencyItem) is { } most)
            free = Math.Min(free, most - spentOnTrip);
        return Math.Max(free, 0);
    }

    /// <summary>How many of an item fit into the bags.</summary>
    public static long Room(ItemInfo item, long roomInStacks, int freeSlots) =>
        item.NeedsNoSlot ? long.MaxValue : roomInStacks + ((long)Math.Max(freeSlots, 0) * Math.Max(item.StackSize, 1));

    /// <summary>All places where the character may buy it, or why there are none.</summary>
    public static (IReadOnlyList<Place> Places, Obstacle Obstacle, string Problem) FindPlaces(Market market, ICharacter character, Want want)
    {
        var name = market.Name(want.ItemId);
        var offers = market.OffersOf(want.ItemId);
        if (offers.Count == 0)
            return ([], Obstacle.NotSold, $"No vendor sells {name}.");

        List<(Shop Shop, Offer Offer)> paid = [.. offers.Where(x => market.CanPay(x.Offer) && (want.Currency is null || want.Currency == x.Offer.Currency))];
        if (paid.Count == 0)
        {
            return ([], Obstacle.NotSold, offers.Any(x => market.CanPay(x.Offer))
                ? $"No vendor sells {name} for {want.Currency!.Value.Name().ToLowerInvariant()}."
                : $"{name} is only traded for gear or materials, and Tireless Shopper doesn't give those away.");
        }

        List<Place> places = [.. market.PlacesOf(want.ItemId).Where(x => paid.Contains((x.Shop, x.Offer)))];
        if (want.Vendor is { } vendor)
        {
            var exact = places.Where(x => x.Counter.VendorId == vendor).ToList();
            // The same person can stand there under another number, depending on the story.
            var own = paid.SelectMany(x => x.Shop.Counters).Any(x => x.VendorId == vendor);
            places = exact.Count > 0 || !own ? exact
                : [.. places.Where(x => x.Spot.Vendor == market.VendorName(vendor) && x.Shop.Counters.Any(y => y.VendorId == vendor))];
            if (places.Count == 0)
                return ([], Obstacle.NotSold, $"This vendor doesn't sell {name}.");
        }

        if (places.Count == 0)
            return ([], Obstacle.NotSold, $"The game's data doesn't tell where anyone who sells {name} stands.");

        List<Place> open = [.. places.Where(x => Access.FindLock(x, character) is null)];
        if (open.Count == 0)
            return ([], Obstacle.Locked, $"{name} isn't unlocked. {Access.FindLock(places[0], character)}");

        List<Place> reachable = [.. open.Where(x => !x.Spot.IsInstance || x.Spot.Territory == character.Territory)];
        return reachable.Count > 0 ? (reachable, Obstacle.None, "")
            : ([], Obstacle.Elsewhere, $"{name} is only sold in {string.Join(" and ", open.Select(x => x.Spot.Zone).Distinct())}. Go there yourself first, then start again.");
    }

    private PlanLine Add(Want want)
    {
        var item = market.Item(want.ItemId);
        var total = item.IsUnique ? Math.Min(want.Total, 1) : want.Total;
        var before = this.planned.GetValueOrDefault(want.ItemId);
        var owned = character.Owned(want.ItemId) + before;
        if (owned >= total)
            return this.Without(want, Obstacle.Owned, before > 0 ? "Another line of the list gets it." : $"You have {owned} already.");

        var best = this.FindBest(want, item, total, owned);
        if (want is { IsFlexible: true, Currency: not null } && best.Obstacle is not Obstacle.None and not Obstacle.Room &&
            this.FindBest(want with { Currency = null, Vendor = null }, item, total, owned, want.Currency) is { IsComplete: true } other)
            best = other;

        this.planned[want.ItemId] = before + best.Gets;
        foreach (var cost in best.Costs)
            this.spent[cost.Item] = this.SpentOn(cost.Item) + (cost.Amount * best.Purchases);
        if (!item.NeedsNoSlot)
            this.slotsTaken += (int)Math.Ceiling(Math.Max(0, best.Gets - character.RoomInStacks(item.Id)) / (double)Math.Max(item.StackSize, 1));
        return best;
    }

    /// <param name="first">Of all currencies, this one is tried first.</param>
    private PlanLine FindBest(Want want, ItemInfo item, long total, long owned, Currency? first = null)
    {
        var (places, obstacle, problem) = FindPlaces(market, character, want);
        if (obstacle != Obstacle.None)
            return this.Without(want, obstacle, problem);

        PlanLine? best = null;
        foreach (var deal in places.GroupBy(x => new Deal(x.Offer)).OrderBy(x => x.First().Offer.Currency != first).ThenBy(x => x.Key))
        {
            var line = this.Fill(want, item, total - owned, owned, [.. deal]);
            if (line.IsComplete)
            {
                best = line;
                break;
            }

            if (best is null || line.Purchases > best.Purchases)
                best = line;
        }

        return best!;
    }

    private long SpentOn(uint currencyItem) => this.spent.GetValueOrDefault(currencyItem);

    private PlanLine Fill(Want want, ItemInfo item, long needed, long owned, Place[] places)
    {
        var offer = places[0].Offer;
        var wanted = (needed + offer.Bundle - 1) / offer.Bundle;
        var possible = wanted;
        var obstacle = Obstacle.None;
        string? problem = null;

        foreach (var cost in offer.Costs)
        {
            var spentBefore = this.SpentOn(cost.Item);
            var balance = character.Balance(cost.Item) - spentBefore;
            var most = Spendable(cost.Item, balance, spentBefore, limits) / cost.Amount;
            if (most >= possible)
                continue;
            possible = most;
            obstacle = Obstacle.Money;
            problem = Words.TooLittle(market, item.Name, cost, wanted, balance, limits);
        }

        var room = Room(item, character.RoomInStacks(item.Id), character.FreeSlots - this.slotsTaken) / offer.Bundle;
        if (room < possible)
        {
            possible = room;
            obstacle = Obstacle.Room;
            problem = $"There isn't enough room in your bags for {wanted * offer.Bundle} {item.Name}.";
        }

        return new PlanLine
        {
            Want = want,
            Name = item.Name,
            Obstacle = obstacle,
            Problem = problem,
            Purchases = possible,
            Gets = possible * offer.Bundle,
            Goal = owned + (possible * offer.Bundle),
            Costs = offer.Costs,
            Places = places,
        };
    }

    private PlanLine Without(Want want, Obstacle obstacle, string problem) =>
        new() { Want = want, Name = market.Name(want.ItemId), Obstacle = obstacle, Problem = problem };

    /// <summary>The same thing for the same price, wherever it is sold. The cheapest comes first.</summary>
    private readonly record struct Deal : IComparable<Deal>
    {
        private readonly int currency;
        private readonly double each;
        private readonly string text;

        public Deal(Offer offer)
        {
            // Gil first, because everyone has some, and tokens last, because they are hard to get. Then what costs less for each piece.
            this.currency = offer.Currency switch { Currency.Gil => 0, { } other => 1 + (int)other, null => int.MaxValue };
            this.each = offer.Costs.Sum(x => (double)x.Amount) / offer.Bundle;
            this.text = $"{offer.Bundle}:{offer.IsHq}:{string.Join(",", offer.Costs.Select(x => $"{x.Item}*{x.Amount}"))}";
        }

        public int CompareTo(Deal other) =>
            this.currency != other.currency ? this.currency.CompareTo(other.currency)
            : this.each != other.each ? this.each.CompareTo(other.each)
            : string.CompareOrdinal(this.text, other.text);
    }
}

public static class Words
{
    /// <summary>Tireless looks for "Insufficient Gil" in this text.</summary>
    public static string TooLittle(Market market, string item, Price cost, long purchases, long balance, ILimits limits)
    {
        var needed = cost.Amount * purchases;
        var text = $"Insufficient {market.Name(cost.Item)} for {item}. Need {needed}, have {balance}";
        if (balance < needed)
            return text + ".";
        if (balance - limits.Keep(cost.Item) < needed)
            return $"{text}, and you want to keep {limits.Keep(cost.Item)}.";
        return $"{text}, but this trip may only spend {limits.PerTrip(cost.Item)}.";
    }

    public static string Costs(Market market, IEnumerable<Price> costs) =>
        string.Join(" and ", costs.Select(x => $"{x.Amount:N0} {market.Name(x.Item)}"));
}
