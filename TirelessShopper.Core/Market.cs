using System.Numerics;

namespace TirelessShopper.Core;

public enum ShopKind
{
    /// <summary>The usual shop, for gil.</summary>
    Gil,

    /// <summary>Exchanges one thing for another.</summary>
    Exchange,

    /// <summary>An exchange with categories and pages, such as the one for scrips.</summary>
    Catalog,

    /// <summary>The quartermaster of a Grand Company.</summary>
    Seals,
}

public readonly record struct Price(uint Item, uint Amount);

/// <summary>One line in a shop.</summary>
public sealed class Offer
{
    public required uint ItemId { get; init; }

    /// <summary>How many come with one purchase.</summary>
    public uint Bundle { get; init; } = 1;

    public bool IsHq { get; init; }

    public required IReadOnlyList<Price> Costs { get; init; }

    /// <summary>Null when it costs tokens or other items, or several currencies.</summary>
    public Currency? Currency { get; init; }

    /// <summary>The game's data tells everything about the price.</summary>
    public bool IsPriceKnown { get; init; } = true;

    public IReadOnlyList<uint> Quests { get; init; } = [];

    public uint Achievement { get; init; }

    /// <summary>The rank in the Grand Company.</summary>
    public byte Rank { get; init; }

    /// <summary>Where to find it: series and page of a catalog, or the two rows of tabs at a quartermaster.</summary>
    public (int First, int Second) Page { get; init; }
}

/// <summary>An entry of a menu on the way to a shop.</summary>
/// <param name="Handler">Its number in the game.</param>
/// <param name="Index">Its place among all entries that the game's data knows.</param>
/// <param name="IsScripted">The menu comes from a script, so its entries may be different.</param>
public sealed record MenuStep(uint Handler, string Name, int Index, bool IsScripted = false);

/// <summary>Someone who opens a shop.</summary>
public sealed record Counter(uint VendorId, IReadOnlyList<MenuStep> Path, IReadOnlyList<uint> Quests);

public sealed class Shop
{
    public required uint Id { get; init; }

    public required ShopKind Kind { get; init; }

    public string Name { get; init; } = "";

    public IReadOnlyList<uint> Quests { get; init; } = [];

    /// <summary>The seasonal event it belongs to, or 0.</summary>
    public uint Festival { get; init; }

    /// <summary>The Grand Company it belongs to, or 0.</summary>
    public byte Company { get; init; }

    public IReadOnlyList<Offer> Offers { get; init; } = [];

    public List<Counter> Counters { get; } = [];
}

/// <summary>Where a vendor stands.</summary>
/// <param name="IsInstance">A place that only the player enters, such as the Occult Crescent.</param>
/// <param name="IsTown">A place without enemies, that is easy to get to.</param>
public sealed record Spot(uint VendorId, string Vendor, uint Territory, string Zone, Vector3 Position, bool IsInstance = false, bool IsTown = false);

/// <param name="IsToken">Something that is mostly there to be traded in, such as the tokens of a raid. Never gear or materials.</param>
public sealed record ItemInfo(uint Id, string Name, bool IsUnique, int StackSize, bool NeedsNoSlot = false, bool IsToken = false);

/// <summary>A place to buy something at: which shop, from whom, and where.</summary>
public sealed record Place(Offer Offer, Shop Shop, Counter Counter, Spot Spot);

/// <summary>Everything that the vendors of the game sell.</summary>
public sealed class Market
{
    private readonly Dictionary<uint, List<(Shop Shop, Offer Offer)>> byItem = [];
    private readonly ILookup<uint, Spot> spots;
    private readonly Dictionary<uint, ItemInfo> items;
    private readonly IReadOnlyDictionary<uint, string> vendors;

    /// <param name="vendors">The names of all vendors, also of those without a known place.</param>
    public Market(
        IEnumerable<Shop> shops,
        IEnumerable<Spot> spots,
        IEnumerable<ItemInfo> items,
        IEnumerable<uint> tomestones,
        IReadOnlyDictionary<uint, string> vendors)
    {
        this.vendors = vendors;
        this.Shops = [.. shops];
        this.spots = spots.ToLookup(x => x.VendorId);
        this.items = items.ToDictionary(x => x.Id);
        this.Tomestones = [.. tomestones];
        foreach (var shop in this.Shops)
        {
            foreach (var offer in shop.Offers)
            {
                if (!this.byItem.TryGetValue(offer.ItemId, out var list))
                    this.byItem[offer.ItemId] = list = [];
                list.Add((shop, offer));
            }
        }
    }

    public IReadOnlyList<Shop> Shops { get; }

    public IReadOnlyList<uint> Tomestones { get; }

    /// <summary>Everything that someone sells for currencies or tokens.</summary>
    public IEnumerable<ItemInfo> Goods => this.byItem.Where(x => x.Value.Any(y => this.CanPay(y.Offer))).Select(x => this.Item(x.Key));

    /// <summary>All tokens that buy something.</summary>
    public IEnumerable<ItemInfo> Tokens => this.byItem.Values.SelectMany(x => x).Select(x => x.Offer).Where(x => x.Currency is null && this.CanPay(x))
        .SelectMany(x => x.Costs).Select(x => x.Item).Distinct().Where(x => !this.IsCurrency(x)).Select(this.Item);

    /// <summary>Whether it costs only what may be given away: currencies and tokens.</summary>
    public bool CanPay(Offer offer) => offer.Currency is not null ||
        (offer.IsPriceKnown && offer.Costs.All(x => this.IsCurrency(x.Item) || this.Item(x.Item).IsToken));

    public ItemInfo Item(uint id) => this.items.GetValueOrDefault(id) ?? new ItemInfo(id, $"Item {id}", false, 1);

    private bool IsCurrency(uint item) => Currencies.Of(item, this.Tomestones) is not null;

    public string Name(uint id) => this.Item(id).Name;

    public IReadOnlyList<(Shop Shop, Offer Offer)> OffersOf(uint item) => this.byItem.TryGetValue(item, out var list) ? list : [];

    public string VendorName(uint vendor) => this.vendors.GetValueOrDefault(vendor) ?? $"Vendor {vendor}";

    public bool HasPlace(uint vendor) => this.spots.Contains(vendor);

    /// <summary>All places that sell it, whether the character may buy there or not.</summary>
    public IEnumerable<Place> PlacesOf(uint item) =>
        from entry in this.OffersOf(item)
        from counter in entry.Shop.Counters
        from spot in this.spots[counter.VendorId]
        select new Place(entry.Offer, entry.Shop, counter, spot);
}
