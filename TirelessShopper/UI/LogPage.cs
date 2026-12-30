using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace TirelessShopper.UI;

/// <summary>What was bought, and what happened since the game was started.</summary>
internal sealed class LogPage(App app, Widgets ui)
{
    private const int MostShown = 500;

    private bool clearing;

    public void Draw()
    {
        ui.Heading("Log");
        if (ui.Button("report", FontAwesomeIcon.Copy, "Copy problem report", Theme.Accent))
            ImGui.SetClipboardText(app.MakeReport());
        ui.Tooltip("Copies what happened, the plugins that take part and the last shop window. Your character's name isn't in it.");

        using var tabs = ImRaii.TabBar("log");
        if (!tabs)
            return;
        using (var bought = ImRaii.TabItem("Bought"))
        {
            if (bought)
                this.DrawBought();
        }

        using var steps = ImRaii.TabItem("What happened");
        if (steps)
            this.DrawSteps();
    }

    private void DrawBought()
    {
        var entries = app.Diary.Entries;
        if (entries.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.History, "Nothing bought yet", "Each purchase shows up here, the latest first.");
            return;
        }

        if (ui.Button("clear", FontAwesomeIcon.Trash, this.clearing ? "Really clear it?" : "Clear", this.clearing ? Theme.Danger : null))
        {
            if (this.clearing)
                app.Diary.Clear();
            this.clearing = !this.clearing;
            return;
        }

        using var table = ImRaii.Table("bought", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, ImGui.GetContentRegionAvail());
        if (!table)
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthFixed, 110 * app.Scale);
        ImGui.TableSetupColumn("What", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Paid", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 3);
        ImGui.TableSetupColumn("For", ImGuiTableColumnFlags.WidthFixed, 80 * app.Scale);
        ImGui.TableHeadersRow();
        foreach (var entry in entries.Reverse().Take(MostShown))
        {
            ImGui.TableNextRow();
            Cell($"{entry.Time.ToLocalTime():dd MMM HH:mm}", Theme.Faint);
            Cell($"{entry.Count} {entry.Item}", Theme.Text);
            Cell(string.Join(", ", entry.Paid.Select(x => $"{x.Amount:N0} {x.Name}")), Theme.Text);
            Cell($"{entry.Vendor}, {entry.Zone}", Theme.Muted);
            Cell(entry.By, Theme.Muted);
        }
    }

    private void DrawSteps()
    {
        if (app.Journal.Lines.Count == 0)
        {
            ui.Empty(FontAwesomeIcon.List, "Nothing here", "What Tireless Shopper does shows up here, the latest first.");
            return;
        }

        using var table = ImRaii.Table("steps", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, ImGui.GetContentRegionAvail());
        if (!table)
            return;
        ImGui.TableSetupColumn("time", ImGuiTableColumnFlags.WidthFixed, 70 * app.Scale);
        ImGui.TableSetupColumn("text", ImGuiTableColumnFlags.WidthStretch);
        foreach (var line in app.Journal.Lines.Reverse())
        {
            ImGui.TableNextRow();
            Cell($"{line.Time:HH:mm:ss}", Theme.Faint);
            Cell(line.Text, Theme.Text);
        }
    }

    private static void Cell(string text, Vector4 color)
    {
        ImGui.TableNextColumn();
        Widgets.Wrapped(text, color);
    }
}
