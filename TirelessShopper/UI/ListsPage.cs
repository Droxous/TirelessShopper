using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using TirelessShopper.Core;

namespace TirelessShopper.UI;

/// <summary>Shopping lists: make, save, preview, start.</summary>
internal sealed class ListsPage(App app, Widgets ui, Action openShop)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(1);

    private readonly PlanView view = new(app, ui);
    private Guid chosen;
    private Guid deleting;
    private DateTime lookedAt;
    private Plan? plan;
    private IReadOnlyList<(Spot, IReadOnlyList<PlanLine>)> stops = [];

    public static string FreeName(IEnumerable<ShoppingList> lists)
    {
        var taken = lists.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var number = 1;
        while (taken.Contains($"List {number}"))
            number++;
        return $"List {number}";
    }

    public void Draw()
    {
        ui.Heading("Lists");
        var lists = app.Config.Lists;
        if (lists.Count == 0)
        {
            if (ui.Button("new", FontAwesomeIcon.Plus, "New list", Theme.Accent))
                this.Add(new ShoppingList { Name = FreeName(lists) });
            ui.Empty(FontAwesomeIcon.ListAlt, "No lists yet", "A list buys several things on one trip.");
            return;
        }

        var list = lists.FirstOrDefault(x => x.Id == this.chosen) ?? lists[0];
        this.Choose(list.Id);
        ImGui.SetNextItemWidth(240 * app.Scale);
        using (var combo = ImRaii.Combo("##list", list.Name))
        {
            if (combo)
            {
                foreach (var option in lists)
                {
                    using var id = ImRaii.PushId(option.Id.ToString());
                    if (ImGui.Selectable(option.Name, option == list))
                        this.Choose(option.Id);
                }
            }
        }

        ImGui.SameLine();
        if (ui.IconButton("new", FontAwesomeIcon.Plus, "New list"))
            this.Add(new ShoppingList { Name = FreeName(lists) });
        ImGui.SameLine();
        if (ui.IconButton("copy", FontAwesomeIcon.Clone, "Make a copy of this list"))
        {
            this.Add(new ShoppingList
            {
                Name = FreeName(lists),
                IsTotal = list.IsTotal,
                Entries = [.. list.Entries.Select(x => new ListEntry { ItemId = x.ItemId, Quantity = x.Quantity, Currency = x.Currency })],
            });
        }

        ImGui.SameLine();
        if (this.deleting == list.Id)
        {
            if (ui.Button("delete", FontAwesomeIcon.Trash, "Really delete it?", Theme.Danger))
            {
                lists.Remove(list);
                app.ConfigChanged();
                return;
            }

            ImGui.SameLine();
            if (ui.Button("keep", FontAwesomeIcon.Undo, "Keep it"))
                this.deleting = default;
        }
        else if (ui.IconButton("delete", FontAwesomeIcon.Trash, "Delete this list"))
        {
            this.deleting = list.Id;
        }

        this.DrawList(list);
    }

    private void Add(ShoppingList list)
    {
        app.Config.Lists.Add(list);
        app.ConfigChanged();
        this.Choose(list.Id);
    }

    private void Choose(Guid id)
    {
        if (this.chosen == id)
            return;
        this.chosen = id;
        this.lookedAt = default;
        this.deleting = default;
    }

    private void Changed()
    {
        this.lookedAt = default;
        app.ConfigChanged();
    }

    private void DrawList(ShoppingList list)
    {
        var name = list.Name;
        ImGui.SetNextItemWidth(240 * app.Scale);
        if (ImGui.InputText("Name", ref name, 64))
            list.Name = name;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            if (list.Name.Trim().Length == 0)
                list.Name = FreeName(app.Config.Lists);
            this.Changed();
        }

        ImGui.SameLine(0, 20 * app.Scale);
        ui.Toggle("Numbers are totals to own", list.IsTotal, x =>
        {
            list.IsTotal = x;
            this.Changed();
        }, "On: buys until you own that many. Off: buys that many on top of what you have, each time you start the list.");

        this.DrawEntries(list);
        if (ui.Button("find", FontAwesomeIcon.Search, "Find something to add"))
            openShop();
        if (list.Entries.Count == 0)
            return;

        ui.SectionTitle("Preview", "Between vendors who sell the same, Tireless Navigation picks the quickest one on the way.");
        if (DateTime.UtcNow - this.lookedAt >= Fresh)
        {
            this.lookedAt = DateTime.UtcNow;
            this.plan = app.MakePlan(list.Wants(app.Character));
            this.stops = Route.Preview(this.plan, app.Character.Territory, app.Character.Position);
        }

        this.view.Draw(this.plan!, this.stops);
        ImGui.Dummy(ui.S(0, 4));
        if (ui.Button("start", FontAwesomeIcon.Play, "Start", Theme.Accent, !app.Desk.IsBusy && this.plan!.ToBuy.Any(), filled: true))
            app.Start(app.MakePlan(list.Wants(app.Character)));
    }

    private void DrawEntries(ShoppingList list)
    {
        using var table = ImRaii.Table("entries", 4, ImGuiTableFlags.RowBg);
        if (!table)
            return;
        ImGui.TableSetupColumn("item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("number", ImGuiTableColumnFlags.WidthFixed, 120 * app.Scale);
        ImGui.TableSetupColumn("currency", ImGuiTableColumnFlags.WidthFixed, 160 * app.Scale);
        ImGui.TableSetupColumn("remove", ImGuiTableColumnFlags.WidthFixed, 34 * app.Scale);
        for (var i = 0; i < list.Entries.Count; i++)
        {
            var entry = list.Entries[i];
            using var id = ImRaii.PushId(i);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            PlanView.ItemIcon(entry.ItemId, ImGui.GetFrameHeight());
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.Text(app.Market!.Name(entry.ItemId));
            ImGui.TableNextColumn();
            var number = entry.Quantity;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputInt("##number", ref number, 1, 10))
            {
                entry.Quantity = Math.Clamp(number, 1, 9999);
                this.Changed();
            }

            ImGui.TableNextColumn();
            this.DrawCurrency(entry);
            ImGui.TableNextColumn();
            if (ui.IconButton("remove", FontAwesomeIcon.Times, "Remove"))
            {
                list.Entries.RemoveAt(i--);
                this.Changed();
            }
        }
    }

    private void DrawCurrency(ListEntry entry)
    {
        ImGui.SetNextItemWidth(-1);
        using var combo = ImRaii.Combo("##currency", entry.Currency?.Name() ?? "Any currency");
        if (!combo)
            return;
        if (ImGui.Selectable("Any currency", entry.Currency is null))
        {
            entry.Currency = null;
            this.Changed();
        }

        foreach (var option in app.Market!.OffersOf(entry.ItemId).Select(x => x.Offer.Currency).OfType<Currency>().Distinct())
        {
            if (!ImGui.Selectable(option.Name(), entry.Currency == option))
                continue;
            entry.Currency = option;
            this.Changed();
        }
    }
}
