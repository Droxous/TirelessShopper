namespace TirelessShopper.Core;

/// <summary>What the desk needs to know before anything can start.</summary>
public interface IShopFacts
{
    bool IsLoggedIn { get; }

    /// <summary>Null while the game's data is still being read.</summary>
    Market? Market { get; }

    /// <summary>Why the character can't travel or buy now, or null.</summary>
    string? FindProblem(IEnumerable<Place> places);
}

/// <summary>Takes requests to buy, checks them, and carries out one at a time.</summary>
public sealed class Desk(
    IShopFacts facts,
    ICharacter character,
    ILimits limits,
    IShopFloor floor,
    Callers callers,
    Patience patience,
    Func<DateTime> clock,
    Action<string> say)
{
    /// <summary>Instead of the number of a currency: whatever pays for it.</summary>
    public const int AnyCurrency = -1;

    private ShoppingTrip? trip;
    private Routine? routine;
    private Guid cancelled;

    /// <summary>Why it was stopped, while the shop is still being closed.</summary>
    private string? failed;

    public event Action<Receipt, string>? Bought;

    /// <summary>When the currency that another plugin names doesn't work out, any other may be used.</summary>
    public bool MayUseOthers { get; set; }

    public Operations Operations { get; } = new();

    public bool IsBusy => this.Operations.Current is not null;

    /// <summary>A request of another plugin. It is only accepted when all of it can be bought, unless it is exact.</summary>
    /// <param name="isExact">Only for the currency that was named, whatever the settings say. For things that nobody has to have, so what is possible is bought.</param>
    public (StartResult Result, Guid Id, string Message) Ask(string? plugin, int currency, (uint ItemId, uint Quantity)[]? items, uint? vendor = null, bool isExact = false)
    {
        var answer = this.Check(plugin, currency, items, vendor, isExact);
        say(answer.Result == StartResult.Started
            ? $"{plugin} asks for {string.Join(", ", items!.Select(x => $"{x.Quantity} {facts.Market!.Name(x.ItemId)}"))}"
            : $"Refused {plugin ?? "an unknown plugin"}: {answer.Message} ({answer.Result})");
        return answer;
    }

    /// <summary>A request of another plugin for a list that the player made. Like when the player starts it, what is possible is bought.</summary>
    public (StartResult Result, Guid Id, string Message) Ask(string? plugin, ShoppingList? list)
    {
        var answer = this.Check(plugin, list);
        say(answer.Result == StartResult.Started
            ? $"{plugin} starts the list {list!.Name}"
            : $"Refused {plugin ?? "an unknown plugin"}: {answer.Message} ({answer.Result})");
        return answer;
    }

    /// <summary>Starts a plan that the player has seen. Buys what is possible. Returns why it can't start, or null.</summary>
    public string? Start(Plan plan, string by)
    {
        if (this.IsBusy)
            return "Something is being bought already.";
        if (!facts.IsLoggedIn || floor.IsLoading || facts.Market is not { } market)
            return "The game's data isn't ready yet.";
        if (!plan.ToBuy.Any())
            return plan.Problems.FirstOrDefault()?.Problem ?? "You have all of it already.";
        if (facts.FindProblem(plan.ToBuy.SelectMany(x => x.Places)) is { } problem)
            return problem;
        this.Begin(plan, market, by);
        return null;
    }

    /// <summary>The vendor that is reached first, of those who sell it to this character. Null when there is none.</summary>
    /// <param name="payment">Only for this item, or null.</param>
    public async Task<Place?> FindQuickest(Want want, uint? payment, CancellationToken token)
    {
        if (!facts.IsLoggedIn || facts.Market is not { } market)
            return null;
        List<Place> places = [.. Planner.FindPlaces(market, character, want).Places
            .Where(x => payment is null || x.Offer.Costs.Any(y => y.Item == payment)).DistinctBy(x => x.Spot)];
        if (places.Count == 0)
            return null;
        var index = await floor.FindClosest([.. places.Select(x => x.Spot)], token).ConfigureAwait(false);
        return index >= 0 && index < places.Count ? places[index] : null;
    }

    public bool Cancel(Guid id)
    {
        if (!this.Operations.Cancel(id))
            return false;
        if (this.cancelled == id)
            return true;
        this.cancelled = id;
        say("Stopped");
        // The steps clean up themselves: the character stops, and the shop is closed.
        this.routine?.Dispose();
        this.routine = new Routine(this.WaitUntilClosed());
        return true;
    }

    public void CancelAll()
    {
        if (this.Operations.Current is { } current)
            this.Cancel(current.Id);
    }

    /// <summary>To be called on every frame.</summary>
    public void Update()
    {
        if (this.routine is not { } running || this.Operations.Current is not { } current)
            return;

        bool over;
        try
        {
            over = running.Update(clock());
        }
        catch (Exception)
        {
            const string why = "Stopped because of an error. The Dalamud log has the details.";
            if (this.failed is not null)
            {
                this.Abort(why);
                throw;
            }

            // The shop is still closed step by step, and the caller logs the error.
            this.failed = why;
            this.routine = new Routine(this.WaitUntilClosed());
            running.Dispose();
            throw;
        }

        // Stopped in the middle, so the shop can still be open.
        if (over && running.Problem is { } trouble && this.failed is null && !floor.IsClosed)
        {
            this.failed = trouble;
            this.routine = new Routine(this.WaitUntilClosed());
            return;
        }

        if (!over)
        {
            if (this.trip is { } trip)
                this.Operations.Progress(Math.Min(trip.Done + 1, trip.Total), trip.Current?.Want.ItemId ?? 0, trip.Status);
            return;
        }

        this.routine = null;
        var trip2 = this.trip!;
        if (current.State == OperationState.CancellationRequested)
            this.End(OperationState.Cancelled, $"Stopped. {trip2.Summary}");
        else if ((this.failed ?? running.Problem ?? trip2.Failure) is { } problem)
            this.End(OperationState.Failed, problem);
        else
            this.End(OperationState.Succeeded, trip2.Summary);
    }

    /// <summary>Stops at once, when the plugin is switched off or the character logs out.</summary>
    public void Abort(string why)
    {
        if (!this.IsBusy)
            return;
        try
        {
            this.routine?.Dispose();
            floor.Halt();
            floor.CloseAll();
        }
        finally
        {
            this.routine = null;
            this.End(OperationState.Failed, why);
        }
    }

    private (StartResult Result, Guid Id, string Message) Check(string? plugin, int currency, (uint ItemId, uint Quantity)[]? items, uint? vendor, bool isExact)
    {
        if (!callers.Check(plugin))
            return NotAllowed(plugin);
        if (currency != AnyCurrency && !Enum.IsDefined((Currency)currency))
            return No(StartResult.InvalidCurrency, $"There is no currency {currency}.");
        if (items is null || items.Length == 0)
            return No(StartResult.EmptyList, "There is nothing on the list.");
        if (items.Any(x => x.ItemId == 0 || x.Quantity == 0))
            return No(StartResult.InvalidQuantity, "Every entry needs an item and a number.");
        if (this.FindRefusal(out var market) is { } refusal)
            return refusal;

        Currency? wanted = currency == AnyCurrency ? null : (Currency)currency;
        var plan = Planner.Make(market, character, limits, items.Select(x => new Want(x.ItemId, x.Quantity, wanted, vendor, this.MayUseOthers && !isExact)));
        // One thing that can't be bought is no reason to make a trip of its own for each of the others.
        if (plan.Problems.FirstOrDefault() is { } line)
        {
            if (!isExact || !plan.ToBuy.Any())
                return No(line);
            say($"{line.Name} is left out: {line.Problem}");
        }

        if (!plan.ToBuy.Any())
            return No(StartResult.EmptyList, "You have all of it already.");
        if (facts.FindProblem(plan.ToBuy.SelectMany(x => x.Places)) is { } problem)
            return No(StartResult.NotReady, problem);
        foreach (var other in plan.ToBuy.Where(x => wanted is not null && x.Offer!.Currency != wanted))
            say($"{other.Name} is paid with {Words.Costs(market, other.Costs)} each, because {wanted!.Value.Name().ToLowerInvariant()} didn't work out");
        return (StartResult.Started, this.Begin(plan, market, plugin!), "Started");
    }

    private (StartResult Result, Guid Id, string Message) Check(string? plugin, ShoppingList? list)
    {
        if (!callers.Check(plugin))
            return NotAllowed(plugin);
        if (list is null)
            return No(StartResult.ListNotFound, "There is no such list.");
        if (this.FindRefusal(out var market) is { } refusal)
            return refusal;

        var plan = Planner.Make(market, character, limits, list.Wants(character));
        if (!plan.ToBuy.Any())
            return plan.Problems.FirstOrDefault() is { } line ? No(line) : No(StartResult.EmptyList, "You have all of it already.");
        if (facts.FindProblem(plan.ToBuy.SelectMany(x => x.Places)) is { } problem)
            return No(StartResult.NotReady, problem);
        return (StartResult.Started, this.Begin(plan, market, plugin!), "Started");
    }

    /// <summary>Why nothing at all can be started now, or null.</summary>
    private (StartResult Result, Guid Id, string Message)? FindRefusal(out Market market)
    {
        market = facts.Market!;
        return !facts.IsLoggedIn ? No(StartResult.NotLoggedIn, "No character is logged in.")
            : market is null ? No(StartResult.NotReady, "Tireless Shopper is still reading the game's shops.")
            : floor.IsLoading ? No(StartResult.NotReady, "The area is still loading.")
            : this.IsBusy ? No(StartResult.Busy, "Something is being bought already.")
            : null;
    }

    private static (StartResult Result, Guid Id, string Message) NotAllowed(string? plugin) =>
        No(StartResult.NotAllowed, $"{plugin ?? "This plugin"} may not buy anything. You can allow it in Tireless Shopper's settings.");

    private static (StartResult Result, Guid Id, string Message) No(PlanLine line) => No(line.Obstacle switch
    {
        Obstacle.Money => StartResult.BelowCurrencyThreshold,
        // Not "not ready", because others take that as a reason to ask again a moment later.
        _ => StartResult.ItemUnavailable,
    }, line.Problem ?? "It can't be bought.");

    private static (StartResult Result, Guid Id, string Message) No(StartResult result, string message) => (result, Guid.Empty, message);

    private Guid Begin(Plan plan, Market market, string by)
    {
        this.trip = new ShoppingTrip(plan, market, character, limits, floor, patience, clock, say, x => this.Bought?.Invoke(x, by));
        this.routine = new Routine(this.trip.Run());
        return this.Operations.Begin(by, this.trip.Total);
    }

    private void End(OperationState state, string message)
    {
        this.trip = null;
        this.failed = null;
        say($"{state}: {message}");
        this.Operations.End(state, message);
    }

    private IEnumerable<Step> WaitUntilClosed()
    {
        var end = clock().AddSeconds(patience.Close);
        while (!floor.IsClosed && clock() < end)
        {
            floor.Close();
            yield return Step.Wait(0.25);
        }
    }
}
