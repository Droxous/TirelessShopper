using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using TirelessShopper.Core;

namespace TirelessShopper.Game;

/// <summary>
/// Reads and operates the shop windows. What is ordered is found by the item, never by its place alone,
/// and an order is only confirmed while the shop has that item selected. Framework thread only.
/// </summary>
internal sealed unsafe class ShopWindows(ShopData shops)
{
    private const string GilShop = "Shop";
    private const string Catalog = "InclusionShop";
    private const string SealShop = "GrandCompanyExchange";
    private const string ItemDialog = "ShopExchangeItemDialog";
    private const string CurrencyDialog = "ShopExchangeCurrencyDialog";
    private const uint HighQuality = 1_000_000;

    /// <summary>Ids of nodes in the quartermaster's window and in the dialogue that asks how many.</summary>
    private const uint FirstRankTab = 37;
    private const uint FirstKindTab = 44;
    private const uint CurrencyDialogConfirm = 17;
    private const int CurrencyDialogNumber = 8;

    /// <summary>Where the quartermaster's window keeps its list: one block of 50 for each column.</summary>
    private const int SealCount = 1;
    private const int SealPrices = 67;
    private const int SealItems = 317;
    private const int SealAsksHowMany = 467;
    private const int SealIcons = 167;
    private const int SealRows = 50;

    private static readonly string[] Exchanges = ["ShopExchangeItem", "ShopExchangeCurrency"];
    private static readonly string[] Shops = [GilShop, .. Exchanges, Catalog, SealShop];
    private static readonly string[] Dialogs = [ItemDialog, CurrencyDialog];

    /// <summary>Questions that belong to a purchase: the price, or that the character can't use the thing.</summary>
    private static readonly uint[] Questions = [3406, 3290, 4928, 11194, 11195, 1939, 1962, 2436, 2437, 11502, 11503, 1979, 11510, 9213, 11517];

    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan ClickAgain = TimeSpan.FromSeconds(3);

    private DateTime nextAction;
    private Pending? order;

    /// <summary>What the last shop window looked like when it was closed, for the problem report.</summary>
    public string LastSeen { get; private set; } = "none";

    /// <summary>The last time a shop had the item, but for another price. It isn't bought then.</summary>
    public string OtherPrice { get; private set; } = "none";

    public static bool IsShopOpen => Shops.Any(GameUi.IsOpen);

    /// <summary>
    /// A question alone doesn't count. An invitation to a party uses the same window and can stay open for minutes, and while a shop asks
    /// something, the shop itself is open as well.
    /// </summary>
    public static bool IsAnythingOpen =>
        IsShopOpen || Dialogs.Any(GameUi.IsOpen) || GameUi.IsOpen(GameUi.Talk) || GameUi.MenuEntries() is not null;

    public Sight Look(Shop shop, Offer offer, out IReadOnlyList<Price> costs)
    {
        var (sight, _, price) = this.Find(shop, offer);
        costs = price;
        return sight;
    }

    public bool Order(Shop shop, Offer offer, long purchases)
    {
        var (sight, row, _) = this.Find(shop, offer);
        if (sight != Sight.Found)
            return false;

        var amount = (int)purchases;
        this.order = new Pending(offer, amount);
        switch (shop.Kind)
        {
            case ShopKind.Gil:
                var seller = ShopEventHandler.AgentProxy.Instance()->Handler;
                if (seller->WaitingForTransactionToFinish)
                    return false;
                seller->BuyItemIndex = row;
                seller->ExecuteBuy(amount);
                return true;
            case ShopKind.Exchange:
                return Exchanges.Any(x => GameUi.Send(x, 0, row, amount, default));
            case ShopKind.Catalog:
                return GameUi.Send(Catalog, 14, (uint)row, (uint)amount);
            case ShopKind.Seals:
                if (GameUi.Number(SealShop, SealAsksHowMany + row) is not > 0)
                    return GameUi.Send(SealShop, 0, row, amount, default, true, false, default, default, default);
                return GameUi.Send(SealShop, 0, row, 1, default, true, true, offer.ItemId,
                    (uint)(GameUi.Number(SealShop, SealIcons + row) ?? 0), offer.Costs[0].Amount);
            default:
                return false;
        }
    }

    public void Confirm(Offer offer)
    {
        if (this.order is not { } pending || pending.Offer != offer)
            return;

        if (GameUi.Question() is { } question)
        {
            if (DateTime.UtcNow - pending.Answered > ClickAgain && Questions.Any(x => GameUi.Matches(question, x)))
            {
                pending.Answered = DateTime.UtcNow;
                GameUi.Answer(true);
            }

            return;
        }

        var name = Dialogs.FirstOrDefault(GameUi.IsOpen);
        if (name is null || DateTime.UtcNow - pending.Confirmed < ClickAgain)
            return;
        var dialog = GameUi.Get(name);
        if (!this.IsSelected(name, offer))
        {
            Svc.Log.Warning($"The shop asks about something else than {offer.ItemId}, so it isn't confirmed");
            dialog->Close(true);
            return;
        }

        if (name == ItemDialog)
        {
            if (GameUi.Click(dialog, ((AddonShopExchangeItemDialog*)dialog)->ExchangeButton))
                pending.Confirmed = DateTime.UtcNow;
            return;
        }

        // The quartermaster asks for the number here, so it is entered first and confirmed a moment later.
        if (GameUi.IsOpen(SealShop) && FindNumber(dialog) is var number && number != null && number->Value != pending.Amount && !pending.HasNumber)
        {
            number->SetValue(pending.Amount);
            pending.HasNumber = true;
            return;
        }

        if (GameUi.Click(dialog, GetButton(dialog, CurrencyDialogConfirm)))
            pending.Confirmed = DateTime.UtcNow;
    }

    /// <summary>Closes one window at a time, the topmost first.</summary>
    public void Close()
    {
        if (!this.MayAct())
            return;
        var isShopping = IsShopOpen || Dialogs.Any(GameUi.IsOpen);
        if (isShopping)
            this.LastSeen = Describe();
        this.order = null;
        if (isShopping && GameUi.Answer(false))
            return;
        if (Dialogs.Any(GameUi.Close) || Exchanges.Any(GameUi.Close) || GameUi.Close(Catalog))
            return;
        if (GameUi.Send(GilShop, -1) || GameUi.Send(SealShop, -1))
            return;
        if (!GameUi.AdvanceDialogue())
            GameUi.LeaveMenu();
    }

    public void CloseAll()
    {
        this.order = null;
        if (IsShopOpen || Dialogs.Any(GameUi.IsOpen))
            GameUi.Answer(false);
        foreach (var name in Dialogs.Concat(Exchanges).Append(Catalog))
            GameUi.Close(name);
        GameUi.Send(GilShop, -1);
        GameUi.Send(SealShop, -1);
        GameUi.LeaveMenu();
    }

    /// <summary>The open shop windows with everything they show.</summary>
    public static string Describe()
    {
        var lines = new List<string>();
        foreach (var name in Shops.Concat(Dialogs).Append(GameUi.YesNo).Where(GameUi.IsOpen))
        {
            var count = GameUi.ValueCount(name);
            var values = Enumerable.Range(0, count).Select(x => (Place: x, Value: GameUi.Text(name, x) ?? GameUi.Number(name, x)?.ToString()))
                .Where(x => x.Value is { Length: > 0 } and not "0").Take(250).Select(x => $"{x.Place}={x.Value}");
            lines.Add($"{name} ({count} values): {string.Join(" | ", values)}");
        }

        return lines.Count == 0 ? "none" : string.Join("\n", lines);
    }

    private (Sight Sight, int Row, IReadOnlyList<Price> Costs) Find(Shop shop, Offer offer) => shop.Kind switch
    {
        ShopKind.Gil when GameUi.IsOpen(GilShop) => FindForGil(shop, offer),
        ShopKind.Exchange when Exchanges.Any(GameUi.IsOpen) => this.FindExchange(offer),
        ShopKind.Catalog when GameUi.IsOpen(Catalog) => this.FindInCatalog(offer),
        ShopKind.Seals when GameUi.IsOpen(SealShop) => this.FindForSeals(offer),
        // It isn't there yet, or another kind of shop opened.
        _ => (IsShopOpen ? Sight.Missing : Sight.Loading, -1, []),
    };

    private static (Sight Sight, int Row, IReadOnlyList<Price> Costs) FindForGil(Shop shop, Offer offer)
    {
        var proxy = ShopEventHandler.AgentProxy.Instance();
        // In the buyback list the same numbers mean other things.
        if (proxy == null || proxy->Handler == null || proxy->Handler->VisibleItemsCount == 0 || proxy->Handler->CurrentMode == 2 || proxy->Handler->BuybackTabActive)
            return (Sight.Loading, -1, []);
        var handler = proxy->Handler;
        if (handler->Info.EventId.Id != shop.Id)
            return (Sight.Missing, -1, []);
        var most = Math.Min(handler->VisibleItemsCount, handler->VisibleItems.Length);
        for (var i = 0; i < most; i++)
        {
            var index = handler->VisibleItems[i];
            if (index < 0 || index >= handler->ItemsCount || index >= handler->Items.Length)
                continue;
            ref var item = ref handler->Items[index];
            if (item.ItemId % HighQuality == offer.ItemId && item.IsHQ == offer.IsHq)
                return (Sight.Found, index, [new Price(Currencies.Gil, (uint)Math.Max(item.PriceBuy, 0))]);
        }

        return (Sight.Missing, -1, []);
    }

    /// <summary>
    /// The windows can name a currency by another number than its item. Tokens are always the item itself, and the same thing
    /// can be there for different ones, so they have to match exactly.
    /// </summary>
    private static bool IsSamePrice(Offer offer, List<Price> shown) =>
        offer.Costs.All(x => shown.Any(y => y.Amount == x.Amount && (offer.Currency is not null || y.Item == x.Item)));

    private (Sight Sight, int Row, IReadOnlyList<Price> Costs) FindExchange(Offer offer)
    {
        var agent = AgentShop.Instance();
        if (agent == null || agent->ItemReceiveCount == 0)
            return (Sight.Loading, -1, []);
        var goods = agent->ItemReceiveSpan;
        var prices = agent->ItemCostSpan;
        var each = goods.Length > 0 ? prices.Length / goods.Length : 0;
        for (var i = 0; i < goods.Length; i++)
        {
            if (goods[i].ItemId % HighQuality != offer.ItemId)
                continue;
            // The same thing can be there more than once, for different prices.
            var shown = new List<Price>();
            for (var j = 0; j < each; j++)
            {
                ref var cost = ref prices[(i * each) + j];
                if (cost.ItemId != 0 && cost.ItemCount != 0)
                    shown.Add(new Price(cost.ItemId % HighQuality, cost.ItemCount));
            }

            if (shown.Count == offer.Costs.Count && IsSamePrice(offer, shown))
                return (Sight.Found, i, offer.Costs);
            this.OtherPrice = $"{offer.ItemId} should cost {Text(offer.Costs)}, but the shop shows {Text(shown)}";
        }

        return (Sight.Missing, -1, []);

        static string Text(IEnumerable<Price> costs) => string.Join(" + ", costs.Select(x => $"{x.Amount} of {x.Item}"));
    }

    private (Sight Sight, int Row, IReadOnlyList<Price> Costs) FindInCatalog(Offer offer)
    {
        var agent = AgentInclusionShop.Instance();
        if (agent == null || agent->Data == null || !agent->Data->IsShopReady || agent->Data->NeedsAddonRefresh)
            return (Sight.Loading, -1, []);
        var data = agent->Data;

        var category = -1;
        for (var i = 0; i < data->CategoryCount && category < 0; i++)
        {
            var index = data->CategoryIndexMap[i];
            if (index < data->Categories.Length && data->Categories[index].InclusionShopSeriesId == offer.Page.First)
                category = i;
        }

        if (category < 0)
            return (Sight.Missing, -1, []);
        if (data->SelectedCategoryIndex != category)
        {
            if (this.MayAct())
                agent->SelectCategory((byte)category);
            return (Sight.Loading, -1, []);
        }

        // The first tab only asks to choose one.
        var tab = -1;
        for (var i = 1; i < data->VisibleSubCategoryCount && tab < 0; i++)
        {
            if (data->SubCategoryIndexMap[i] == offer.Page.Second)
                tab = i;
        }

        if (tab < 0)
            return (Sight.Missing, -1, []);
        if (data->SelectedSubCategoryTab != tab)
        {
            if (this.MayAct())
                data->SelectSubCategory((byte)tab);
            return (Sight.Loading, -1, []);
        }

        var values = ((AddonInclusionShop*)GameUi.Get(Catalog))->TypedAtkValues;
        if (values == null)
            return (Sight.Loading, -1, []);
        var most = Math.Min(values->ItemCount.UInt, (uint)values->Items.Length);
        for (var i = 0; i < most; i++)
        {
            ref var item = ref values->Items[i];
            if (item.ItemId.UInt % HighQuality == offer.ItemId && Costs(ref item, offer))
                return (Sight.Found, i, offer.Costs);
        }

        return (Sight.Missing, -1, []);

        static bool Costs(ref AddonInclusionShop.InclusionShopAtkValues.InclusionShopItem item, Offer offer)
        {
            var shown = new List<Price>();
            for (var i = 0; i < item.GiveAmount.Length; i++)
                shown.Add(new Price(item.GiveItemId[i].UInt % HighQuality, item.GiveAmount[i].UInt));
            return IsSamePrice(offer, shown);
        }
    }

    private (Sight Sight, int Row, IReadOnlyList<Price> Costs) FindForSeals(Offer offer)
    {
        var addon = GameUi.Get(SealShop);
        var rank = GetTab(addon, FirstRankTab + (uint)offer.Page.First);
        var kind = GetTab(addon, FirstKindTab + (uint)offer.Page.Second);
        if (rank == null || kind == null)
            return (Sight.Loading, -1, []);
        foreach (var tab in new[] { (nint)rank, (nint)kind })
        {
            var button = (AtkComponentRadioButton*)tab;
            if (button->IsSelected)
                continue;
            if (!button->IsEnabled)
                return (Sight.Missing, -1, []);
            if (this.MayAct())
                GameUi.Click(addon, (AtkComponentButton*)button);
            return (Sight.Loading, -1, []);
        }

        var count = Math.Min(GameUi.Number(SealShop, SealCount) ?? 0, SealRows);
        for (var i = 0; i < count; i++)
        {
            if (GameUi.Number(SealShop, SealItems + i) == offer.ItemId && GameUi.Number(SealShop, SealPrices + i) is > 0 and var price)
                return (Sight.Found, i, [offer.Costs[0] with { Amount = (uint)price }]);
        }

        return (Sight.Missing, -1, []);
    }

    /// <summary>Whether the open question is about this item.</summary>
    private bool IsSelected(string dialog, Offer offer)
    {
        var name = shops.Market?.Name(offer.ItemId);
        for (var i = 0; i < GameUi.ValueCount(dialog); i++)
        {
            if (GameUi.Number(dialog, i) is { } number && number % HighQuality == offer.ItemId || GameUi.Text(dialog, i)?.Trim() == name)
                return true;
        }

        if (Exchanges.Any(GameUi.IsOpen))
        {
            var agent = AgentShop.Instance();
            var goods = agent->ItemReceiveSpan;
            return agent->SelectedItemIndex >= 0 && agent->SelectedItemIndex < goods.Length && goods[agent->SelectedItemIndex].ItemId % HighQuality == offer.ItemId;
        }

        if (GameUi.IsOpen(Catalog) && AgentInclusionShop.Instance()->Data is var data && data != null)
        {
            var values = ((AddonInclusionShop*)GameUi.Get(Catalog))->TypedAtkValues;
            return data->SelectedItemIndex < values->Items.Length && values->Items[data->SelectedItemIndex].ItemId.UInt % HighQuality == offer.ItemId;
        }

        // The quartermaster got the item itself along with the order.
        return GameUi.IsOpen(SealShop);
    }

    private static AtkComponentRadioButton* GetTab(AtkUnitBase* addon, uint node)
    {
        var found = addon == null ? null : addon->GetNodeById(node);
        return found == null ? null : found->GetAsAtkComponentRadioButton();
    }

    private static AtkComponentButton* GetButton(AtkUnitBase* addon, uint node)
    {
        var found = addon->GetNodeById(node);
        return found == null ? null : found->GetAsAtkComponentButton();
    }

    private static AtkComponentNumericInput* FindNumber(AtkUnitBase* addon)
    {
        if (addon->UldManager.NodeListCount <= CurrencyDialogNumber)
            return null;
        var node = addon->UldManager.NodeList[CurrencyDialogNumber];
        if (node == null)
            return null;
        var component = node->GetComponent();
        return component != null && component->GetComponentType() == ComponentType.NumericInput ? (AtkComponentNumericInput*)component : null;
    }

    private bool MayAct()
    {
        if (DateTime.UtcNow < this.nextAction)
            return false;
        this.nextAction = DateTime.UtcNow + Between;
        return true;
    }

    private sealed class Pending(Offer offer, int amount)
    {
        public Offer Offer => offer;

        public int Amount => amount;

        public bool HasNumber { get; set; }

        public DateTime Answered { get; set; }

        public DateTime Confirmed { get; set; }
    }
}
