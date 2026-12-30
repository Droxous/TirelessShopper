using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using TirelessShopper.Core;

namespace TirelessShopper.UI;

internal enum Page
{
    Shop,
    Lists,
    Log,
    Settings,
}

/// <summary>Navigation on the left, the selected page on the right.</summary>
internal sealed class MainWindow : Window
{
    private readonly App app;
    private readonly Widgets ui;
    private readonly ShopPage shop;
    private readonly ListsPage lists;
    private readonly LogPage log;
    private readonly SettingsPage settings;
    private Page page;
    private IDisposable? theme;

    public MainWindow(App app)
        : base($"{App.Name}###TirelessShopperMain", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        this.app = app;
        this.ui = new Widgets(app);
        this.shop = new ShopPage(app, this.ui);
        this.lists = new ListsPage(app, this.ui, () => this.page = Page.Shop);
        this.log = new LogPage(app, this.ui);
        this.settings = new SettingsPage(app, this.ui);
        this.Size = new Vector2(900, 620);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(760, 480), MaximumSize = new Vector2(float.MaxValue) };
    }

    public void Open(Page wanted)
    {
        this.page = wanted;
        this.IsOpen = true;
        this.BringToFront();
    }

    public override void PreDraw() => this.theme = Theme.Push(this.app.Scale);

    public override void Draw()
    {
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Sidebar))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.ui.S(12, 14)))
        using (var sidebar = ImRaii.Child("sidebar", new Vector2(168 * this.app.Scale, 0), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            if (sidebar)
                this.DrawSidebar();
        }

        ImGui.SameLine(0, 0);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.ui.S(18, 14));
        using var content = ImRaii.Child("content", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding);
        if (!content)
            return;

        this.DrawStatus();
        if (this.page is Page.Shop or Page.Lists && !this.DrawIsReady())
            return;

        switch (this.page)
        {
            case Page.Shop:
                this.shop.Draw();
                break;
            case Page.Lists:
                this.lists.Draw();
                break;
            case Page.Log:
                this.log.Draw();
                break;
            case Page.Settings:
                this.settings.Draw();
                break;
        }
    }

    public override void PostDraw()
    {
        this.theme?.Dispose();
        this.theme = null;
    }

    private bool DrawIsReady()
    {
        if (!this.app.IsLoggedIn)
            this.ui.Empty(FontAwesomeIcon.Moon, "No character logged in", "This shows up once you are in the game.");
        else if (this.app.Shops.Problem is { } problem)
            this.ui.Empty(FontAwesomeIcon.ExclamationTriangle, "The shops can't be read", problem);
        else if (this.app.Market is null)
            this.ui.Empty(FontAwesomeIcon.HourglassHalf, "Reading the game's shops", "This takes a few seconds after the login.");
        else
            return true;
        return false;
    }

    /// <summary>What is being bought, or how the last purchase ended.</summary>
    private void DrawStatus()
    {
        var operations = this.app.Desk.Operations;
        if ((operations.Current ?? operations.Last) is not { } operation)
            return;

        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, this.ui.S(12, 9)))
        using (var panel = ImRaii.Child("status", new Vector2(0, 62 * this.app.Scale), false, ImGuiWindowFlags.AlwaysUseWindowPadding | ImGuiWindowFlags.NoScrollbar))
        {
            if (!panel)
                return;
            var (icon, color, title) = operation.State switch
            {
                OperationState.Succeeded => (FontAwesomeIcon.CheckCircle, Theme.Good, "Done"),
                OperationState.Failed => (FontAwesomeIcon.ExclamationTriangle, Theme.Warning, "Didn't work"),
                OperationState.Cancelled => (FontAwesomeIcon.StopCircle, Theme.Muted, "Stopped"),
                _ => (FontAwesomeIcon.ShoppingBag, Theme.Accent, operation.ItemId != 0 ? this.app.Market?.Name(operation.ItemId) ?? "Buying" : "Buying"),
            };
            this.ui.Icon(icon, color);
            ImGui.SameLine();
            Widgets.Text(operation.Total > 1 ? $"{title}  ({operation.Index} of {operation.Total})" : title, color);
            ImGui.SameLine();
            Widgets.Text($"for {operation.By}", Theme.Faint);
            if (!operation.IsOver)
            {
                ImGui.SameLine(ImGui.GetContentRegionMax().X - (90 * this.app.Scale));
                if (this.ui.Button("stop", FontAwesomeIcon.Stop, "Stop", Theme.Danger, operation.State == OperationState.Running))
                    this.app.Desk.CancelAll();
            }

            ImGui.SetCursorPosY(32 * this.app.Scale);
            Widgets.Text(operation.Message, Theme.Text);
            this.ui.Tooltip(operation.Message);
        }

        ImGui.Dummy(this.ui.S(0, 2));
    }

    private void DrawSidebar()
    {
        this.DrawNavigation(Page.Shop, FontAwesomeIcon.Search, "Find and buy");
        this.DrawNavigation(Page.Lists, FontAwesomeIcon.ListAlt, "Lists");
        this.DrawNavigation(Page.Log, FontAwesomeIcon.History, "Log");
        this.DrawNavigation(Page.Settings, FontAwesomeIcon.Cog, "Settings");
    }

    private void DrawNavigation(Page target, FontAwesomeIcon icon, string label)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 34 * this.app.Scale);
        var origin = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(label, size))
            this.page = target;

        var active = this.page == target;
        var draw = ImGui.GetWindowDrawList();
        if (active || ImGui.IsItemHovered())
            draw.AddRectFilled(origin, origin + size, (active ? Theme.PanelHover : Theme.Panel).U32(), 6 * this.app.Scale);

        using (this.app.PushIconFont())
        {
            var glyph = icon.ToIconString();
            var center = origin + new Vector2(20 * this.app.Scale, size.Y / 2);
            draw.AddText(center - (ImGui.CalcTextSize(glyph) / 2), (active ? Theme.Accent : Theme.Faint).U32(), glyph);
        }

        draw.AddText(origin + new Vector2(38 * this.app.Scale, (size.Y - ImGui.GetTextLineHeight()) / 2), (active ? Theme.Text : Theme.Muted).U32(), label);
    }
}
