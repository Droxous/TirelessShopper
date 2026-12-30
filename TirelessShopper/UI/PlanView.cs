using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Lumina.Excel.Sheets;
using TirelessShopper.Core;

namespace TirelessShopper.UI;

/// <summary>Shows what a plan buys, what it costs, and where it goes.</summary>
internal sealed class PlanView(App app, Widgets ui)
{
    public static void ItemIcon(uint item, float size)
    {
        var icon = Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(item)?.Icon ?? 0;
        if (icon == 0)
            ImGui.Dummy(new Vector2(size));
        else
            ImGui.Image(Svc.Textures.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty().Handle, new Vector2(size));
    }

    public void Draw(Plan plan, IReadOnlyList<(Spot Spot, IReadOnlyList<PlanLine> Lines)> stops)
    {
        var market = app.Market!;
        foreach (var line in plan.Problems)
        {
            ui.Icon(FontAwesomeIcon.ExclamationTriangle, Theme.Warning);
            ImGui.SameLine();
            Widgets.Wrapped(line.Problem ?? "", Theme.Warning);
        }

        if (stops.Count == 0)
        {
            Widgets.Text(plan.Lines.Count > 0 && !plan.Problems.Any() ? "You have all of it already." : "Nothing can be bought.", Theme.Muted);
            return;
        }

        var number = 1;
        foreach (var (spot, lines) in stops)
        {
            Widgets.Text($"{number++}.", Theme.Accent);
            ImGui.SameLine();
            ImGui.Text(spot.Vendor);
            ImGui.SameLine();
            Widgets.Text(spot.Zone, Theme.Muted);
            foreach (var line in lines)
            {
                ImGui.Dummy(ui.S(14, 0));
                ImGui.SameLine();
                ItemIcon(line.Want.ItemId, ImGui.GetTextLineHeight());
                ImGui.SameLine();
                ImGui.Text($"{line.Gets} {line.Name}");
                ImGui.SameLine();
                Widgets.Text(Words.Costs(market, line.Costs.Select(x => x with { Amount = (uint)Math.Min(x.Amount * line.Purchases, uint.MaxValue) })), Theme.Muted);
            }
        }

        ImGui.Dummy(ui.S(0, 2));
        Widgets.Text("Together", Theme.Faint);
        foreach (var cost in plan.Costs)
        {
            ImGui.SameLine();
            ui.Pill($"{Words.Costs(market, [cost])} of {app.Character.Balance(cost.Item):N0}", Theme.Accent);
        }
    }
}
