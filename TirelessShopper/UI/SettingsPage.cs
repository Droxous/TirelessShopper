using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using TirelessShopper.Core;
using TirelessShopper.Plugins;

namespace TirelessShopper.UI;

internal sealed class SettingsPage(App app, Widgets ui)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(3);

    private List<uint> tokens = [];
    private DateTime countedAt;

    public void Draw()
    {
        ui.Heading("Settings");
        using var tabs = ImRaii.TabBar("settings");
        if (!tabs)
            return;
        DrawTab("Limits", this.DrawLimits);
        DrawTab("Other plugins", this.DrawPlugins);
    }

    private static void DrawTab(string name, Action draw)
    {
        using var tab = ImRaii.TabItem(name);
        if (!tab)
            return;
        using var content = ImRaii.Child(name, Vector2.Zero);
        if (content)
            draw();
    }

    private void DrawLimits()
    {
        ui.SectionTitle("What to keep", "Tireless Shopper never spends more than this leaves you with, also when another plugin asks. A trip is one list or one request. Tokens show up while you have some.");
        if (app.Market is not { } market)
        {
            Widgets.Text("This shows up once a character is logged in and the shops are read.", Theme.Muted);
            return;
        }

        using var table = ImRaii.Table("limits", 4, ImGuiTableFlags.RowBg);
        if (!table)
            return;
        ImGui.TableSetupColumn("Currency", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("You have", ImGuiTableColumnFlags.WidthFixed, 100 * app.Scale);
        ImGui.TableSetupColumn("Always keep", ImGuiTableColumnFlags.WidthFixed, 130 * app.Scale);
        ImGui.TableSetupColumn("Most for one trip", ImGuiTableColumnFlags.WidthFixed, 150 * app.Scale);
        ImGui.TableHeadersRow();
        var isLoggedIn = app.IsLoggedIn;
        Currency[] order = [Currency.Gil, .. Enum.GetValues<Currency>().Where(x => x != Currency.Gil)];
        if (DateTime.UtcNow - this.countedAt > Fresh)
        {
            // There are hundreds of tokens, so only those that matter now are listed.
            this.countedAt = DateTime.UtcNow;
            this.tokens = [.. market.Tokens.Where(x => app.Config.Minimums.ContainsKey(x.Id) || app.Config.TripLimits.ContainsKey(x.Id) ||
                                                       (isLoggedIn && app.Character.Balance(x.Id) > 0)).OrderBy(x => x.Name).Select(x => x.Id)];
        }

        foreach (var item in order.SelectMany(x => Currencies.Items(x, market.Tomestones)).Concat(this.tokens))
        {
            using var id = ImRaii.PushId((int)item);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            PlanView.ItemIcon(item, ImGui.GetFrameHeight());
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.Text(market.Name(item));
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            Widgets.Text(isLoggedIn ? $"{app.Character.Balance(item):N0}" : "", Theme.Muted);
            ImGui.TableNextColumn();
            this.DrawLimit("keep", "nothing", app.Config.Minimums, item);
            ImGui.TableNextColumn();
            this.DrawLimit("trip", "no limit", app.Config.TripLimits, item);
        }
    }

    /// <summary>An empty field, or zero, means that there is no such limit.</summary>
    private void DrawLimit(string id, string none, Dictionary<uint, long> limits, uint item)
    {
        var text = limits.TryGetValue(item, out var limit) ? limit.ToString() : "";
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.InputTextWithHint($"##{id}", none, ref text, 12, ImGuiInputTextFlags.CharsDecimal))
            return;
        // "100.000" and "100,000" mean the same.
        var digits = string.Concat(text.Where(char.IsAsciiDigit));
        if (long.TryParse(digits, out var value) && value > 0)
            limits[item] = value;
        else
            limits.Remove(item);
        app.ConfigChanged();
    }

    private void DrawPlugins()
    {
        ui.SectionTitle("Tireless Navigation");
        if (app.IsLoggedIn && app.Navigation.FindProblem() is { } problem)
            Widgets.Wrapped(problem, Theme.Warning);
        else
            Widgets.Text(app.IsLoggedIn ? "Ready" : "Log in to see whether it is ready.", app.IsLoggedIn ? Theme.Good : Theme.Muted);

        ui.SectionTitle("Knightshopper", "Tireless asks for its purchases under Knightshopper's name. While that isn't installed, Tireless Shopper answers.");
        ui.Toggle("Answer in place of Knightshopper", app.Config.AnswerForKnightshopper, x =>
        {
            app.Config.AnswerForKnightshopper = x;
            app.ConfigChanged();
        });
        if (Endpoints.IsKnightshopperInstalled)
            Widgets.Wrapped("Knightshopper is installed, so its name is left alone and Tireless buys with it. Uninstall Knightshopper to let Tireless Shopper take over.", Theme.Warning);
        else if (app.AnswersForKnightshopper)
            Widgets.Text("Tireless buys with Tireless Shopper.", Theme.Good);

        ui.SectionTitle("Who may buy", "Other plugins only spend your currencies when you allow it here.");
        ui.Toggle("Use another currency when the one they ask for doesn't work", app.Config.UseOtherCurrencies, x =>
        {
            app.Config.UseOtherCurrencies = x;
            app.ConfigChanged();
        }, "For example tomestones or raid tokens for a piece of gear, when it isn't sold for gil or you don't have enough. What you want to keep is always kept.");
        ImGui.Dummy(ui.S(0, 2));

        foreach (var plugin in app.Callers.Allowed.Order().ToList())
        {
            using var id = ImRaii.PushId(plugin);
            if (ui.IconButton("forbid", FontAwesomeIcon.Times, "Don't allow it anymore"))
            {
                app.Callers.Forbid(plugin);
                app.CallersChanged();
            }

            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.Text(plugin);
        }

        foreach (var plugin in Callers.Known.Where(x => !app.Callers.Allowed.Contains(x)))
            this.DrawAllow(plugin, "may not buy anything now");
        foreach (var plugin in app.Callers.Refused.Except(Callers.Known).Order().ToList())
            this.DrawAllow(plugin, "wanted to buy something");
    }

    private void DrawAllow(string plugin, string why)
    {
        using var id = ImRaii.PushId(plugin);
        if (ui.Button("allow", FontAwesomeIcon.Check, "Allow", Theme.Accent))
        {
            app.Callers.Allow(plugin);
            app.CallersChanged();
        }

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        Widgets.Text($"{plugin} {why}", Theme.Muted);
    }
}
