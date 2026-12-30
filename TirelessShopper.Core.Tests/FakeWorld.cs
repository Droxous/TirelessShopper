using System.Numerics;
using TirelessShopper.Core;

namespace TirelessShopper.Core.Tests;

/// <summary>A small game: a character with a purse, and shops that can be made to misbehave.</summary>
internal sealed class FakeWorld : ICharacter, ILimits, IShopFloor, IShopFacts
{
    public const uint Potion = 100;
    public const uint Ether = 101;
    public const uint Ring = 102;
    public const uint Dye = 103;
    public const uint Sword = 104;
    public const uint Poetics = 28;
    public const uint Book = 105;
    public const uint Near = 1;
    public const uint Far = 2;
    public const uint Trader = 3;

    private readonly List<(DateTime When, Action Do)> later = [];
    private Spot? goal;
    private DateTime arrives;
    private Spot? at;

    public FakeWorld()
    {
        this.Shops =
        [
            Shop(500, Near, Gil(Potion, 10), Gil(Ring, 100), Gil(Sword, 50)),
            Shop(501, Far, Gil(Potion, 10), Gil(Ether, 20)),
            Shop(502, Trader, ShopKind.Exchange, new Offer { ItemId = Dye, Bundle = 3, Costs = [new Price(Poetics, 25)], Currency = Currency.Tomestone }),
        ];
        this.Rebuild();
    }

    public DateTime Now { get; private set; } = new(2026, 1, 1);

    public List<Shop> Shops { get; }

    public List<Spot> Spots { get; } =
    [
        new(Near, "Nia", 10, "Town", new Vector3(5, 0, 0)),
        new(Far, "Fay", 20, "Field", new Vector3(0, 0, 0)),
        new(Trader, "Tom", 10, "Town", new Vector3(50, 0, 0)),
    ];

    public Dictionary<uint, long> Bags { get; } = [];

    public Dictionary<uint, long> Purse { get; } = new() { [Currencies.Gil] = 1000, [Poetics] = 100 };

    public Dictionary<uint, long> Kept { get; } = [];

    public Dictionary<uint, long> TripLimits { get; } = [];

    public HashSet<uint> Quests { get; } = [];

    public List<string> Log { get; } = [];

    public List<(uint Vendor, uint Item, long Purchases)> Orders { get; } = [];

    public int Talks { get; private set; }

    // How the world misbehaves.
    public int OrdersIgnored { get; set; }

    public double Delay { get; set; } = 0.5;

    public bool LosesItems { get; set; }

    public HashSet<uint> Absent { get; } = [];

    public HashSet<uint> Silent { get; } = [];

    public HashSet<uint> Unreachable { get; } = [];

    public bool NeverArrives { get; set; }

    public bool NavigationIsSilent { get; set; }

    public bool NeverCloses { get; set; }

    /// <summary>How often the shop has to be closed until it does.</summary>
    public int ClosesLate { get; set; }

    public uint? WrongPrice { get; set; }

    // ICharacter
    public int FreeSlots { get; set; } = 10;

    public byte Company { get; set; } = 1;

    public byte CompanyRank { get; set; } = 5;

    public uint Territory { get; set; } = 10;

    public Vector3 Position { get; set; }

    // IShopFacts
    public bool IsLoggedIn { get; set; } = true;

    public Market? Market { get; set; }

    public string? Problem { get; set; }

    // IShopFloor
    public string? Obstacle { get; set; }

    public bool IsLoading { get; set; }

    public bool IsWayTaken { get; set; }

    public bool IsMapBuilding { get; set; }

    public bool IsWalking => this.goal is not null;

    public string? WayProblem { get; private set; }

    public bool HasNoWay { get; set; } = true;

    /// <summary>Thrown by the next look into the shop.</summary>
    public Exception? Error { get; set; }

    public bool HasShopOpen => this.OpenShop is not null;

    public bool IsClosed => this.OpenShop is null && this.Menu is null && !this.IsWalking;

    public Shop? OpenShop { get; private set; }

    public uint? Menu { get; private set; }

    public Dictionary<uint, long> Everything => this.Bags;

    public static Offer Gil(uint item, uint price) => new() { ItemId = item, Costs = [new Price(Currencies.Gil, price)], Currency = Currency.Gil };

    public static Shop Shop(uint id, uint vendor, params Offer[] offers) => Shop(id, vendor, ShopKind.Gil, offers);

    public static Shop Shop(uint id, uint vendor, ShopKind kind, params Offer[] offers)
    {
        var shop = new Shop { Id = id, Kind = kind, Offers = offers };
        shop.Counters.Add(new Counter(vendor, [new MenuStep(id, "", 0)], []));
        return shop;
    }

    public void Rebuild() => this.Market = new Market(this.Shops, this.Spots,
        [
            new ItemInfo(Potion, "Potion", false, 999), new ItemInfo(Ether, "Ether", false, 999), new ItemInfo(Ring, "Ring", true, 1),
            new ItemInfo(Dye, "Dye", false, 999), new ItemInfo(Sword, "Sword", false, 1),
            new ItemInfo(Currencies.Gil, "Gil", false, 1), new ItemInfo(Poetics, "Poetics", false, 1),
            new ItemInfo(Book, "Book", false, 999, IsToken: true),
        ],
        [Poetics], this.Spots.ToDictionary(x => x.VendorId, x => x.Vendor));

    public void Tick(double seconds = 0.05)
    {
        this.Now = this.Now.AddSeconds(seconds);
        foreach (var (when, act) in this.later.Where(x => x.When <= this.Now).ToList())
        {
            this.later.Remove((when, act));
            act();
        }

        if (this.goal is not { } spot || this.NeverArrives || this.Now < this.arrives)
            return;
        this.goal = null;
        if (this.Unreachable.Contains(spot.VendorId))
        {
            this.WayProblem = "There is a wall.";
            return;
        }

        (this.at, this.Territory, this.Position, this.WayProblem) = (spot, spot.Territory, spot.Position, null);
    }

    public long Owned(uint item) => this.Bags.GetValueOrDefault(item);

    public long Balance(uint currencyItem) => this.Purse.GetValueOrDefault(currencyItem);

    public long RoomInStacks(uint item) => this.Bags.GetValueOrDefault(item) is > 0 and var count && this.Market!.Item(item).StackSize is > 1 and var stack ? stack - (count % stack) : 0;

    public bool IsQuestDone(uint quest) => this.Quests.Contains(quest);

    public bool? HasAchievement(uint achievement) => null;

    public bool IsFestivalOn(uint festival) => false;

    public string QuestName(uint quest) => $"Quest {quest}";

    public string AchievementName(uint achievement) => $"Achievement {achievement}";

    public long Keep(uint currencyItem) => this.Kept.GetValueOrDefault(currencyItem);

    public long? PerTrip(uint currencyItem) => this.TripLimits.TryGetValue(currencyItem, out var most) ? most : null;

    public string? FindProblem(IEnumerable<Place> places) => this.Problem;

    public Task<int> FindClosest(IReadOnlyList<Spot> spots, CancellationToken token)
    {
        if (this.NavigationIsSilent)
            return new TaskCompletionSource<int>().Task;
        for (var i = 0; i < spots.Count; i++)
        {
            if (!this.Unreachable.Contains(spots[i].VendorId) && spots[i].Territory == this.Territory)
                return Task.FromResult(i);
        }

        return Task.FromResult(spots.ToList().FindIndex(x => !this.Unreachable.Contains(x.VendorId)));
    }

    public bool IsAt(Spot spot) => this.at == spot;

    public void GoTo(Spot spot) => (this.goal, this.arrives, this.at, this.WayProblem) = (spot, this.Now.AddSeconds(5), null, "It isn't over yet.");

    public void Halt() => this.goal = null;

    public bool Talk(uint vendor)
    {
        if (this.at?.VendorId != vendor || this.Absent.Contains(vendor))
            return false;
        this.Talks++;
        this.Menu = vendor;
        return true;
    }

    public void Steer(Counter counter)
    {
        if (this.Menu is not { } vendor || this.Silent.Contains(vendor))
            return;
        this.OpenShop = this.Shops.First(x => x.Counters.Any(y => y.VendorId == vendor && y == counter));
        this.Menu = null;
    }

    public void StartOver()
    {
    }

    public void CloseAll() => (this.OpenShop, this.Menu) = (null, null);

    public bool TryOtherEntry(Counter counter) => false;

    public Sight Look(Shop shop, Offer offer, out IReadOnlyList<Price> costs)
    {
        if (this.Error is { } error)
        {
            this.Error = null;
            throw error;
        }

        costs = this.WrongPrice is { } price ? [offer.Costs[0] with { Amount = price }] : offer.Costs;
        return this.OpenShop?.Offers.Contains(offer) == true ? Sight.Found : Sight.Missing;
    }

    public bool Order(Shop shop, Offer offer, long purchases)
    {
        this.Orders.Add((shop.Counters[0].VendorId, offer.ItemId, purchases));
        if (this.OrdersIgnored > 0)
        {
            this.OrdersIgnored--;
            return true;
        }

        this.later.Add((this.Now.AddSeconds(this.Delay), () =>
        {
            foreach (var cost in offer.Costs)
                this.Purse[cost.Item] -= (this.WrongPrice ?? cost.Amount) * purchases;
            if (!this.LosesItems)
                this.Bags[offer.ItemId] = this.Owned(offer.ItemId) + (offer.Bundle * purchases);
        }));
        return true;
    }

    public void Confirm(Offer offer)
    {
    }

    public void Close()
    {
        if ((this.OpenShop is not null && this.ClosesLate-- > 0) || this.NeverCloses)
            return;
        (this.OpenShop, this.Menu) = (null, null);
    }

    public Desk OpenDesk(Callers? callers = null) => new(this, this, this, this, callers ?? new Callers(), new Patience(), () => this.Now, this.Log.Add);

    /// <summary>Lets the desk work until it is done, and tells how long it took.</summary>
    public double Finish(Desk desk, double most = 3600)
    {
        var start = this.Now;
        while (desk.IsBusy)
        {
            desk.Update();
            this.Tick();
            Assert.True((this.Now - start).TotalSeconds < most, "It never ended. " + string.Join("\n", this.Log));
        }

        return (this.Now - start).TotalSeconds;
    }
}
