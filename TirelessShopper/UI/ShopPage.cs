using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using TirelessShopper.Core;

namespace TirelessShopper.UI;

/// <summary>Finds who sells something, and buys it.</summary>
internal sealed class ShopPage(App app, Widgets ui)
{
    private const int MostShown = 200;

    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(1);

    private readonly PlanView view = new(app, ui);
    private string search = "";
    private Currency? currency;
    private (string, Currency?, Market?) seen;
    private List<ItemInfo> found = [];
    private uint chosen;
    private int quantity = 1;
    private DateTime lookedAt;
    private Plan? plan;
    private IReadOnlyList<(Spot, IReadOnlyList<PlanLine>)> stops = [];
    private List<(Place Place, string? Lock)> places = [];
    private Task<Place?>? quickest;

    public void Draw()
    {
        ui.Heading("Find and buy");
        ImGui.SetNextItemWidth(280 * app.Scale);
        ImGui.InputTextWithHint("##search", "Name of an item", ref this.search, 64);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(170 * app.Scale);
        using (var combo = ImRaii.Combo("##currency", this.currency?.Name() ?? "Any currency"))
        {
            if (combo)
            {
                if (ImGui.Selectable("Any currency", this.currency is null))
                    this.currency = null;
                foreach (var option in Enum.GetValues<Currency>())
                {
                    if (ImGui.Selectable(option.Name(), this.currency == option))
                        this.currency = option;
                }
            }
        }

        this.Search();
        var width = ImGui.GetContentRegionAvail().X * 0.42f;
        using (var list = ImRaii.Child("found", new Vector2(width, 0)))
        {
            if (list)
                this.DrawFound();
        }

        ImGui.SameLine(0, 16 * app.Scale);
        using var details = ImRaii.Child("details", Vector2.Zero);
        if (details)
            this.DrawDetails();
    }

    private void Search()
    {
        var now = (this.search.Trim(), this.currency, app.Market);
        if (now == this.seen)
            return;
        this.seen = now;
        var market = app.Market!;
        this.found = now.Item1.Length < 2 && this.currency is null ? [] :
        [
            .. market.Goods.Where(x => x.Name.Contains(now.Item1, StringComparison.CurrentCultureIgnoreCase) &&
                                       (this.currency is null || market.OffersOf(x.Id).Any(y => y.Offer.Currency == this.currency)))
                .OrderBy(x => !x.Name.StartsWith(now.Item1, StringComparison.CurrentCultureIgnoreCase)).ThenBy(x => x.Name).Take(MostShown),
        ];
    }

    private void DrawFound()
    {
        if (this.found.Count == 0)
        {
            Widgets.Wrapped(this.search.Trim().Length < 2 && this.currency is null
                ? "Type a name, or choose a currency to see what it buys." : "No vendor sells anything like that.", Theme.Muted);
            return;
        }

        var size = ImGui.GetTextLineHeight() * 1.3f;
        foreach (var item in this.found)
        {
            using var id = ImRaii.PushId((int)item.Id);
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable("##item", this.chosen == item.Id, ImGuiSelectableFlags.None, new Vector2(0, size)))
                this.Choose(item.Id);
            var end = ImGui.GetCursorPos();
            ImGui.SetCursorPos(start);
            PlanView.ItemIcon(item.Id, size);
            ImGui.SameLine();
            ImGui.Text(item.Name);
            ImGui.SetCursorPos(end);
        }

        if (this.found.Count == MostShown)
            Widgets.Text("There is more. Type more of the name.", Theme.Faint);
    }

    private void Choose(uint item)
    {
        this.chosen = item;
        this.quantity = (int)Math.Min(app.Character.Owned(item) + 1, 9999);
        this.lookedAt = default;
        this.quickest = null;
    }

    private void Look()
    {
        if (DateTime.UtcNow - this.lookedAt < Fresh)
            return;
        this.lookedAt = DateTime.UtcNow;
        this.plan = app.MakePlan([new Want(this.chosen, this.quantity, this.currency)]);
        this.stops = Route.Preview(this.plan, app.Character.Territory, app.Character.Position);
        this.places =
        [
            .. app.Market!.PlacesOf(this.chosen).Where(x => app.Market.CanPay(x.Offer) && (this.currency is null || this.currency == x.Offer.Currency))
                .DistinctBy(x => (x.Spot, string.Join(",", x.Offer.Costs))).Select(x => (x, Access.FindLock(x, app.Character)))
                .OrderBy(x => x.Item2 is not null).ThenBy(x => x.x.Spot.Zone).Take(60),
        ];
    }

    private void DrawDetails()
    {
        if (this.chosen == 0)
        {
            ui.Empty(FontAwesomeIcon.ShoppingBag, "Nothing chosen", "Choose an item on the left.");
            return;
        }

        this.Look();
        var market = app.Market!;
        PlanView.ItemIcon(this.chosen, 32 * app.Scale);
        ImGui.SameLine();
        using (ImRaii.Group())
        {
            ImGui.Text(market.Name(this.chosen));
            Widgets.Text($"You have {app.Character.Owned(this.chosen):N0}", Theme.Muted);
        }

        ui.Number("to own afterwards", this.quantity, 1, 9999, x =>
        {
            this.quantity = x;
            this.lookedAt = default;
        }, help: "The total in your bags, not how many to buy.");

        if (ui.Button("buy", FontAwesomeIcon.ShoppingCart, "Buy", Theme.Accent, !app.Desk.IsBusy && this.plan!.ToBuy.Any(), filled: true))
            app.Start(this.plan!);
        ImGui.SameLine();
        this.DrawAddToList();

        ui.SectionTitle("What happens");
        this.view.Draw(this.plan!, this.stops);

        ui.SectionTitle("Who sells it");
        this.DrawQuickest();
        foreach (var (place, isLocked) in this.places)
        {
            ui.Icon(isLocked is null ? FontAwesomeIcon.Check : FontAwesomeIcon.Lock, isLocked is null ? Theme.Good : Theme.Faint);
            ImGui.SameLine();
            Widgets.Text(place.Spot.Vendor, isLocked is null ? Theme.Text : Theme.Muted);
            ImGui.SameLine();
            Widgets.Text($"{place.Spot.Zone}, {Words.Costs(market, place.Offer.Costs)}{(place.Offer.Bundle > 1 ? $" for {place.Offer.Bundle}" : "")}", Theme.Muted);
            if (isLocked is not null)
                ui.Tooltip(isLocked);
        }

        if (this.places.Count == 0)
            Widgets.Wrapped("The game's data doesn't tell where these vendors stand.", Theme.Muted);
    }

    private void DrawQuickest()
    {
        if (this.quickest is null)
        {
            if (ui.Button("quickest", FontAwesomeIcon.Route, "Find the quickest", enabled: this.places.Any(x => x.Lock is null)))
                this.quickest = app.Desk.FindQuickest(new Want(this.chosen, 1, this.currency), null, CancellationToken.None);
            return;
        }

        if (!this.quickest.IsCompleted)
            Widgets.Text("Tireless Navigation is looking for the quickest one.", Theme.Muted);
        else if (!this.quickest.IsCompletedSuccessfully)
            Widgets.Wrapped($"Tireless Navigation can't tell: {this.quickest.Exception?.GetBaseException().Message}", Theme.Warning);
        else if (this.quickest.Result is not { } place)
            Widgets.Text("There is no way to any of them.", Theme.Warning);
        else
            Widgets.Text($"Quickest to reach: {place.Spot.Vendor} in {place.Spot.Zone}", Theme.Accent);
    }

    private void DrawAddToList()
    {
        if (ui.Button("add", FontAwesomeIcon.Plus, "Add to a list"))
            ImGui.OpenPopup("lists");
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, ui.S(10, 8));
        using var popup = ImRaii.Popup("lists");
        if (!popup)
            return;
        ShoppingList? target = null;
        foreach (var list in app.Config.Lists)
        {
            using var id = ImRaii.PushId(list.Id.ToString());
            if (ImGui.Selectable(list.Name))
                target = list;
        }

        if (ImGui.Selectable("New list"))
            app.Config.Lists.Add(target = new ShoppingList { Name = ListsPage.FreeName(app.Config.Lists) });
        if (target is null)
            return;
        target.Add(this.chosen, this.quantity, this.currency);
        app.ConfigChanged();
    }
}
