using System.Numerics;

namespace TirelessShopper.Core;

public enum Sight
{
    /// <summary>The window is still loading or turning to the right page.</summary>
    Loading,
    Found,
    Missing,
}

/// <summary>Everything a trip does in the game. All calls return at once.</summary>
public interface IShopFloor
{
    /// <summary>Why the character can't do anything right now, or null. For example a fight or a cutscene.</summary>
    string? Obstacle { get; }

    bool IsLoading { get; }

    /// <summary>Another plugin or the player walks with Tireless Navigation.</summary>
    bool IsWayTaken { get; }

    bool IsWalking { get; }

    /// <summary>Tireless Navigation can't set out before it knows the ground, and that can take minutes in a new zone.</summary>
    bool IsMapBuilding { get; }

    /// <summary>How the last way ended. Null when it got there.</summary>
    string? WayProblem { get; }

    /// <summary>The last way failed because there is none, not because something came in between.</summary>
    bool HasNoWay { get; }

    bool HasShopOpen { get; }

    /// <summary>No shop, menu or dialogue is open, and the character stands still.</summary>
    bool IsClosed { get; }

    /// <summary>The place in the list of the one that is reached first, or -1 when there is no way to any.</summary>
    Task<int> FindClosest(IReadOnlyList<Spot> spots, CancellationToken token);

    bool IsAt(Spot spot);

    void GoTo(Spot spot);

    void Halt();

    /// <summary>Gets off the mount and speaks to the vendor. False when nobody is there.</summary>
    bool Talk(uint vendor);

    /// <summary>Answers the dialogue and the menus on the way to the shop.</summary>
    void Steer(Counter counter);

    /// <summary>Another thing is looked for, so entries that were wrong before may be right now.</summary>
    void StartOver();

    /// <summary>The menu led to the wrong shop. Returns whether there is another entry to try.</summary>
    bool TryOtherEntry(Counter counter);

    /// <summary>Turns to the page of an offer and looks for it.</summary>
    Sight Look(Shop shop, Offer offer, out IReadOnlyList<Price> costs);

    /// <summary>Orders it. Nothing is ordered when the shop doesn't have exactly this item selected.</summary>
    bool Order(Shop shop, Offer offer, long purchases);

    /// <summary>Agrees to the order, if the game asks.</summary>
    void Confirm(Offer offer);

    /// <summary>Closes the topmost window. To be called until nothing is open.</summary>
    void Close();

    /// <summary>Closes all windows of the shop at once, when there is no time left to wait for each.</summary>
    void CloseAll();
}

/// <summary>Every wait has an end.</summary>
public sealed record Patience
{
    /// <summary>In seconds, like all others. Tireless Navigation answers within a minute once it knows the ground.</summary>
    public double Choose { get; init; } = 65;

    public double Way { get; init; } = 480;

    /// <summary>On the way, but on the same spot.</summary>
    public double Standstill { get; init; } = 60;

    public double WayTaken { get; init; } = 60;

    public double Obstacle { get; init; } = 60;

    public double OpenShop { get; init; } = 15;

    public double FindOffer { get; init; } = 8;

    public double TakeOrder { get; init; } = 3;

    public double Arrival { get; init; } = 10;

    /// <summary>Before it counts again, when it's unclear whether a purchase went through.</summary>
    public double CountAgain { get; init; } = 3;

    public double Close { get; init; } = 10;

    /// <summary>Tireless gives up after 15 minutes, so this has to be over before.</summary>
    public double Everything { get; init; } = 780;

    public double EachFurtherStop { get; init; } = 240;

    /// <summary>For a long list Tireless waits half an hour.</summary>
    public double EverythingAtMost { get; init; } = 1700;

    /// <summary>How often to talk to the same vendor.</summary>
    public int Talks { get; init; } = 3;

    /// <summary>How many vendors to try for the same thing.</summary>
    public int Vendors { get; init; } = 3;
}

public sealed record Receipt(DateTime Time, uint ItemId, string Item, long Count, IReadOnlyList<Price> Paid, string Vendor, string Zone);

/// <summary>Goes to the vendors of a plan and buys. The bags decide what was bought.</summary>
public sealed class ShoppingTrip
{
    private const int MostAtOnce = 99;
    private const double Pause = 0.25;

    private readonly Market market;
    private readonly ICharacter character;
    private readonly ILimits limits;
    private readonly IShopFloor floor;
    private readonly Patience patience;
    private readonly Action<string> say;
    private readonly Action<Receipt> bought;
    private readonly Func<DateTime> clock;
    private readonly List<PlanLine> left;
    private readonly HashSet<Spot> givenUp = [];
    private readonly Dictionary<PlanLine, int> vendorsTried = [];
    private readonly Dictionary<uint, long> spent = [];
    private readonly List<string> failures = [];
    private readonly Dictionary<PlanLine, long> purchased = [];
    private readonly Dictionary<PlanLine, string> lastTrouble = [];
    private readonly DateTime deadline;

    /// <summary>Why the last step didn't work, and whether trying again at the same vendor makes sense.</summary>
    private (string Text, bool IsFinal)? trouble;

    public ShoppingTrip(
        Plan plan,
        Market market,
        ICharacter character,
        ILimits limits,
        IShopFloor floor,
        Patience patience,
        Func<DateTime> clock,
        Action<string> say,
        Action<Receipt> bought)
    {
        this.market = market;
        this.character = character;
        this.limits = limits;
        this.floor = floor;
        this.patience = patience;
        this.clock = clock;
        this.say = say;
        this.bought = bought;
        this.left = [.. plan.ToBuy];
        this.Total = this.left.Count;
        this.deadline = clock().AddSeconds(Math.Min(patience.Everything + (patience.EachFurtherStop * Math.Max(0, this.left.Count - 1)), Math.Max(patience.Everything, patience.EverythingAtMost)));
    }

    public int Total { get; }

    public int Done => this.Total - this.left.Count;

    public PlanLine? Current { get; private set; }

    public string Status { get; private set; } = "Starting";

    /// <summary>What couldn't be bought, and why. Null when everything was.</summary>
    public string? Failure => this.failures.Count == 0 ? null : string.Join(" ", this.failures.Distinct());

    public string Summary
    {
        get
        {
            var things = this.purchased.Where(x => x.Value > 0).Select(x => $"{x.Value} {x.Key.Name}").ToList();
            return things.Count == 0 ? "Nothing had to be bought." : $"Bought {string.Join(", ", things)}.";
        }
    }

    public IEnumerable<Step> Run()
    {
        try
        {
            while (this.left.Count > 0)
            {
                this.CheckDeadline();
                yield return Step.Do(this.WaitUntilFree());

                Spot? stop = null;
                yield return Step.Do(this.Choose(x => stop = x));
                if (stop is null)
                    break;

                foreach (var line in this.left.Where(x => Sells(x, stop)).ToList())
                    this.vendorsTried[line] = this.vendorsTried.GetValueOrDefault(line) + 1;

                yield return Step.Do(this.Travel(stop));
                if (this.trouble is { } way)
                    this.Remember(this.left.Where(x => Sells(x, stop)), way.Text);
                else
                    yield return Step.Do(this.BuyAt(stop));
                this.GiveUp(stop);
            }
        }
        finally
        {
            // Also when it is stopped in the middle.
            this.floor.Halt();
            this.floor.Close();
            this.Current = null;
        }

        yield return Step.Do(this.Leave());
    }

    private static bool Sells(PlanLine line, Spot spot) => line.Places.Any(x => x.Spot == spot);

    private void CheckDeadline()
    {
        if (this.clock() > this.deadline)
            throw new RoutineException("It took too long, so it was stopped.");
    }

    private void Tell(string status)
    {
        if (this.Status == status)
            return;
        this.Status = status;
        this.say(status);
    }

    private IEnumerable<Step> WaitUntilFree()
    {
        if (this.floor is { Obstacle: null, IsLoading: false })
            yield break;
        this.Tell($"Waiting: {this.floor.Obstacle ?? "the area is loading."}");
        yield return Step.Until(() => this.floor is { Obstacle: null, IsLoading: false }, this.patience.Obstacle);
        if (this.floor.Obstacle is { } obstacle)
            throw new RoutineException(obstacle);
    }

    private IEnumerable<Step> Choose(Action<Spot?> chosen)
    {
        var spots = Route.Candidates(this.left, this.givenUp);
        // All vendors that are left can be out of reach, then others may still sell a part of it.
        while (spots.Count > 0)
        {
            // With only one left there is nothing to compare, and walking there shows whether there is a way.
            if (spots.Count == 1)
            {
                chosen(spots[0]);
                yield break;
            }

            this.Tell("Looking for the quickest vendor");
            using var cancel = new CancellationTokenSource();
            var search = this.floor.FindClosest(spots, cancel.Token);
            var asked = this.clock();
            var end = asked.AddSeconds(this.patience.Choose);
            while (!search.IsCompleted && this.clock() < end)
            {
                yield return Step.Wait(Pause);
                this.CheckDeadline();
                if (this.floor.IsMapBuilding && (this.clock() - asked).TotalSeconds < this.patience.Way)
                    end = this.clock().AddSeconds(this.patience.Choose);
            }

            var index = search.IsCompletedSuccessfully ? search.Result : -2;
            if (!search.IsCompleted)
                cancel.Cancel();
            _ = search.ContinueWith(x => x.Exception, TaskScheduler.Default);

            if (index == -2)
            {
                this.say("Tireless Navigation didn't tell which vendor is quickest, so the nearest one is taken.");
                index = Route.Guess(spots, this.character.Territory, this.character.Position);
            }

            if (index >= 0 && index < spots.Count)
            {
                chosen(spots[index]);
                yield break;
            }

            // Tireless reads "route was found" and doesn't ask for this item again for a while.
            this.trouble = ($"No route was found to {string.Join(", ", spots.Select(x => $"{x.Vendor} in {x.Zone}").Distinct().Take(3))}.", true);
            this.say(this.trouble.Value.Text);
            this.Remember(this.left.Where(x => spots.Any(y => Sells(x, y))), this.trouble.Value.Text);
            foreach (var spot in spots)
                this.GiveUp(spot);
            spots = Route.Candidates(this.left, this.givenUp);
        }

        chosen(null);
    }

    /// <summary>Leaves a spot for good, and every line that nobody else sells.</summary>
    private void GiveUp(Spot spot)
    {
        this.givenUp.Add(spot);
        foreach (var line in this.left.Where(x => Sells(x, spot)).ToList())
        {
            var othersSell = line.Places.Any(x => !this.givenUp.Contains(x.Spot));
            if (othersSell && this.vendorsTried.GetValueOrDefault(line) < this.patience.Vendors)
                continue;
            this.left.Remove(line);
            this.failures.Add(this.lastTrouble.GetValueOrDefault(line) ?? $"No vendor could be used for {line.Name}.");
        }
    }

    private void Remember(IEnumerable<PlanLine> lines, string text)
    {
        foreach (var line in lines)
            this.lastTrouble[line] = text;
    }

    private IEnumerable<Step> Travel(Spot spot)
    {
        this.trouble = null;
        for (var tries = 0; tries < 2 && !this.floor.IsAt(spot); tries++)
        {
            // A fight on the way ends the first try, and nobody teleports in the middle of it.
            yield return Step.Do(this.WaitUntilFree());
            if (this.floor.IsWayTaken)
            {
                this.Tell("Waiting until Tireless Navigation is free");
                yield return Step.Until(() => !this.floor.IsWayTaken, this.patience.WayTaken,
                    "Tireless Navigation is walking for someone else, and that isn't interrupted.");
            }

            this.Tell($"Going to {spot.Vendor} in {spot.Zone}");
            this.floor.GoTo(spot);
            var end = this.clock().AddSeconds(this.patience.Way);
            var place = this.character.Position;
            var moved = this.clock();
            var stuck = false;
            while (this.floor.IsWalking && !stuck)
            {
                yield return Step.Wait(Pause);
                this.CheckDeadline();
                var now = this.clock();
                if (Vector3.Distance(place, this.character.Position) > 1 || this.floor.IsLoading || this.floor.IsMapBuilding || this.floor.Obstacle is not null)
                    (place, moved) = (this.character.Position, now);
                stuck = now > end || (now - moved).TotalSeconds > this.patience.Standstill;
            }

            if (stuck)
            {
                this.floor.Halt();
                this.trouble = ($"The way to {spot.Vendor} in {spot.Zone} got stuck.", true);
            }
            else if (this.floor.WayProblem is { } problem)
            {
                this.trouble = (this.floor.HasNoWay
                    ? $"No route was found to {spot.Vendor} in {spot.Zone}: {problem}"
                    : $"The way to {spot.Vendor} in {spot.Zone} was interrupted: {problem}", true);
            }
            else
            {
                this.trouble = null;
                break;
            }

            this.say(this.trouble.Value.Text);
            yield return Step.Wait(2);
        }

        if (this.floor.IsAt(spot))
            this.trouble = null;
        yield return Step.Until(() => !this.floor.IsLoading, 30);
    }

    private IEnumerable<Step> BuyAt(Spot spot)
    {
        foreach (var line in this.left.Where(x => Sells(x, spot)).ToList())
        {
            this.Current = line;
            foreach (var place in line.Places.Where(x => x.Spot == spot).ToList())
            {
                for (var talks = 0; talks < this.patience.Talks; talks++)
                {
                    this.CheckDeadline();
                    this.trouble = null;
                    yield return Step.Do(this.OpenAndBuy(line, place));
                    if (this.trouble is not { } problem)
                        break;

                    this.say(problem.Text);
                    this.Remember([line], problem.Text);
                    yield return Step.Do(this.CloseShop());
                    if (problem.IsFinal)
                        break;
                    if (talks + 1 < this.patience.Talks)
                        this.Tell($"Talking to {spot.Vendor} again");
                }

                if (this.trouble is null)
                {
                    this.left.Remove(line);
                    break;
                }
            }
        }
    }

    private IEnumerable<Step> OpenAndBuy(PlanLine line, Place place)
    {
        // It can have arrived late, after the last look.
        if (this.Missing(line) <= 0)
            yield break;

        this.floor.StartOver();
        IReadOnlyList<Price> costs = [];
        var sight = Sight.Missing;
        if (this.floor.HasShopOpen)
            yield return Step.Do(this.Find(place, (x, y) => (sight, costs) = (x, y)));
        if (sight != Sight.Found && this.floor.HasShopOpen)
            yield return Step.Do(this.CloseShop());

        while (sight != Sight.Found)
        {
            this.CheckDeadline();
            yield return Step.Do(this.OpenShop(place));
            if (this.trouble is not null)
                yield break;
            yield return Step.Do(this.Find(place, (x, y) => (sight, costs) = (x, y)));
            if (sight == Sight.Found)
                break;
            if (sight == Sight.Loading)
            {
                this.trouble = ($"The shop of {place.Spot.Vendor} didn't load.", false);
                yield break;
            }

            if (!this.floor.TryOtherEntry(place.Counter))
            {
                this.trouble = ($"{place.Spot.Vendor} doesn't offer {line.Name} to you.", true);
                yield break;
            }

            yield return Step.Do(this.CloseShop());
        }

        while (this.Missing(line) > 0 && this.trouble is null)
            yield return Step.Do(this.BuyOnce(line, place, costs));
    }

    /// <summary>Another line can get the same item for something else, so each only buys its own share.</summary>
    private long Missing(PlanLine line) =>
        Math.Min(line.Goal - this.character.Owned(line.Want.ItemId), line.Gets - this.purchased.GetValueOrDefault(line));

    private IEnumerable<Step> Find(Place place, Action<Sight, IReadOnlyList<Price>> found)
    {
        var sight = Sight.Loading;
        IReadOnlyList<Price> costs = [];
        yield return Step.Until(() => (sight = this.floor.Look(place.Shop, place.Offer, out costs)) != Sight.Loading, this.patience.FindOffer);
        // The list can fill up a moment after the window opens.
        if (sight == Sight.Missing)
        {
            yield return Step.Wait(1);
            sight = this.floor.Look(place.Shop, place.Offer, out costs);
        }

        found(sight, costs);
    }

    private IEnumerable<Step> OpenShop(Place place)
    {
        this.Tell($"Talking to {place.Spot.Vendor}");
        yield return Step.Do(this.WaitUntilFree());
        var start = this.clock();
        var end = start.AddSeconds(this.patience.OpenShop);
        var talked = DateTime.MinValue;
        while (!this.floor.HasShopOpen)
        {
            var now = this.clock();
            if (now > end)
            {
                this.trouble = ($"{place.Spot.Vendor} didn't open the shop.", false);
                yield break;
            }

            if (!this.floor.IsClosed)
            {
                this.floor.Steer(place.Counter);
            }
            else if ((now - talked).TotalSeconds > 3)
            {
                if (this.floor.Talk(place.Spot.VendorId))
                {
                    talked = now;
                }
                else if (talked == DateTime.MinValue && (now - start).TotalSeconds > 5)
                {
                    this.trouble = ($"{place.Spot.Vendor} isn't there.", true);
                    yield break;
                }
            }

            yield return Step.Wait(Pause);
        }
    }

    private IEnumerable<Step> BuyOnce(PlanLine line, Place place, IReadOnlyList<Price> costs)
    {
        this.CheckDeadline();
        var offer = place.Offer;
        var item = this.market.Item(line.Want.ItemId);
        var purchases = (this.Missing(line) + offer.Bundle - 1) / offer.Bundle;
        purchases = Math.Min(purchases, item.StackSize > 1 ? MostAtOnce : 1);

        foreach (var cost in costs)
        {
            var planned = offer.Costs.FirstOrDefault(x => x.Item == cost.Item).Amount;
            if (cost.Amount <= planned)
                continue;
            this.trouble = ($"{line.Name} costs {Words.Costs(this.market, [cost])} here instead of {planned:N0}, so it isn't bought.", true);
            yield break;
        }

        // The shop's own price counts, and what is in the purse right now. A teleport costs, too.
        foreach (var cost in costs)
        {
            var balance = this.character.Balance(cost.Item);
            var most = Planner.Spendable(cost.Item, balance, this.spent.GetValueOrDefault(cost.Item), this.limits) / Math.Max(cost.Amount, 1);
            if (most < purchases && most > 0 && item.StackSize > 1)
                purchases = most;
            else if (most == 0)
            {
                this.trouble = (Words.TooLittle(this.market, line.Name, cost, purchases, balance, this.limits), true);
                yield break;
            }
        }

        var room = Planner.Room(item, this.character.RoomInStacks(item.Id), this.character.FreeSlots) / offer.Bundle;
        if (room == 0)
        {
            this.trouble = ($"Your bags are full, so {line.Name} can't be bought.", true);
            yield break;
        }

        purchases = Math.Min(purchases, room);
        var payment = costs.Count > 0 ? costs[0].Item : Currencies.Gil;
        var before = this.CountNow(line, payment);
        this.Tell($"Buying {purchases * offer.Bundle} {line.Name}");
        var isOrdered = false;
        // The shop can still be working on the last order.
        yield return Step.Until(() => isOrdered || (isOrdered = this.floor.Order(place.Shop, offer, purchases)), this.patience.TakeOrder);
        if (!isOrdered)
        {
            this.trouble = ($"The shop didn't take the order for {line.Name}.", false);
            yield break;
        }

        var ordered = purchases * offer.Bundle;
        yield return Step.Until(() =>
        {
            if (BuyCheck.Judge(before, this.CountNow(line, payment), ordered, false) == Verdict.Arrived)
                return true;
            this.floor.Confirm(offer);
            return false;
        }, this.patience.Arrival);

        var verdict = BuyCheck.Judge(before, this.CountNow(line, payment), ordered, true);
        if (verdict != Verdict.Arrived)
        {
            // Nothing can be on its way anymore once the shop is closed and some time has passed.
            this.say($"It's unclear whether {line.Name} was bought, so the bags are counted again.");
            yield return Step.Do(this.CloseShop());
            yield return Step.Wait(this.patience.CountAgain);
            verdict = BuyCheck.Judge(before, this.CountNow(line, payment), ordered, true);
        }

        var now = this.CountNow(line, payment);
        if (now.Items > before.Items)
            this.Note(line, place, costs, now.Items - before.Items);

        this.trouble = verdict switch
        {
            Verdict.Arrived when this.floor.HasShopOpen || this.Missing(line) <= 0 => null,
            Verdict.Arrived or Verdict.Partly => ($"Only a part of {line.Name} arrived so far.", false),
            Verdict.PaidOnly => throw new RoutineException(
                $"{line.Name} was paid for, but it isn't in your bags. Nothing is bought again, so that you don't pay twice."),
            _ => ($"The purchase of {line.Name} didn't go through.", false),
        };
    }

    private Count CountNow(PlanLine line, uint payment) => new(this.character.Owned(line.Want.ItemId), this.character.Balance(payment));

    private void Note(PlanLine line, Place place, IReadOnlyList<Price> costs, long count)
    {
        var times = (count + place.Offer.Bundle - 1) / place.Offer.Bundle;
        Price[] paid = [.. costs.Select(x => x with { Amount = (uint)Math.Min(x.Amount * times, uint.MaxValue) })];
        foreach (var price in paid)
            this.spent[price.Item] = this.spent.GetValueOrDefault(price.Item) + price.Amount;
        this.purchased[line] = this.purchased.GetValueOrDefault(line) + count;
        this.say($"Bought {count} {line.Name} for {Words.Costs(this.market, paid)}");
        this.bought(new Receipt(this.clock(), line.Want.ItemId, line.Name, count, paid, place.Spot.Vendor, place.Spot.Zone));
    }

    private IEnumerable<Step> CloseShop()
    {
        var end = this.clock().AddSeconds(this.patience.Close);
        while (!this.floor.IsClosed && this.clock() < end)
        {
            this.floor.Close();
            yield return Step.Wait(Pause);
        }
    }

    private IEnumerable<Step> Leave()
    {
        yield return Step.Do(this.CloseShop());
        if (!this.floor.IsClosed)
            this.say("The shop is still open. Close it by hand.");
    }
}
