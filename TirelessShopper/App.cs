using System.Reflection;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using TirelessShopper.Core;
using TirelessShopper.Game;
using TirelessShopper.Plugins;

namespace TirelessShopper;

/// <summary>Everything that lives as long as the plugin.</summary>
internal sealed class App : IDisposable, IShopFacts
{
    public const string Name = "Tireless Shopper";

    private static readonly string[] Related = ["Tireless", Navigation.PluginName, "MappingTheRealm", Endpoints.Knightshopper, "MogVault", "JunkAway", "TirelessDuty"];

    private readonly Endpoints endpoints;
    private readonly ShopWindows windows;
    private readonly ShopFloor floor;
    private bool isLoading;
    private DateTime nextLook;

    public App()
    {
        this.Config = Configuration.Load();
        this.Callers = new Callers();
        if (this.Config.AllowedPlugins is { } allowed)
            this.Callers.Allowed = [.. allowed];
        this.Shops = new ShopData();
        this.Character = new Character(this.Shops);
        this.Navigation = new Navigation();
        this.windows = new ShopWindows(this.Shops);
        this.floor = new ShopFloor(this.Navigation, this.windows);
        this.Diary = OpenDiary();
        this.Desk = new Desk(this, this.Character, this.Config, this.floor, this.Callers, new Patience(), () => DateTime.UtcNow, this.Journal.Add);
        this.Desk.MayUseOthers = this.Config.UseOtherCurrencies;
        this.Desk.Bought += this.OnBought;
        this.endpoints = new Endpoints(this);
        Svc.Framework.Update += this.OnUpdate;
        Svc.ClientState.Logout += this.OnLogout;
        Svc.PluginInterface.ActivePluginsChanged += this.OnPluginsChanged;
    }

    public Configuration Config { get; }

    public Callers Callers { get; }

    public ShopData Shops { get; }

    public Character Character { get; }

    public Navigation Navigation { get; }

    public Desk Desk { get; }

    public Diary Diary { get; }

    public Journal Journal { get; } = new();

    public bool AnswersForKnightshopper => this.endpoints.AnswersForKnightshopper;

    public bool IsLoggedIn => Character.IsLoggedIn;

    public Market? Market => this.Shops.Market;

    /// <summary>
    /// Other plugins wait until this is false: its own shop is closed, and the character stands still. A shop that someone else
    /// opened, such as JunkAway to sell there, is none of its business.
    /// </summary>
    public bool IsBusy => this.Desk.IsBusy || this.Navigation.IsWalking;

    public float Scale => ImGuiHelpers.GlobalScale;

    public IDisposable PushIconFont() => Svc.PluginInterface.UiBuilder.IconFontHandle.Push();

    public void ConfigChanged()
    {
        this.Config.Save();
        this.Desk.MayUseOthers = this.Config.UseOtherCurrencies;
        this.endpoints.Refresh();
    }

    public void CallersChanged()
    {
        this.Config.AllowedPlugins = [.. this.Callers.Allowed];
        this.ConfigChanged();
    }

    public string? FindProblem(IEnumerable<Place> places)
    {
        if (Character.Obstacle is { } obstacle)
            return obstacle;
        if (Character.IsLoading)
            return "The area is still loading.";
        if (Character.InDuty && !places.Any(x => x.Spot.IsInstance && x.Spot.Territory == this.Character.Territory))
            return "You are in a duty.";
        if (ShopWindows.IsShopOpen)
            return "A shop is open. Close it first.";
        if (Character.IsOccupied)
            return "You are busy with something else.";
        return this.Navigation.FindProblem();
    }

    public Plan MakePlan(IEnumerable<Want> wants) => Planner.Make(this.Market!, this.Character, this.Config, wants);

    public void Start(Plan plan)
    {
        if (this.Desk.Start(plan, "You") is { } problem)
            Svc.Chat.PrintError(problem, Name);
    }

    public string MakeReport()
    {
        var last = this.Desk.Operations.Last;
        var current = this.Desk.Operations.Current;
        var plugins = Svc.PluginInterface.InstalledPlugins.Where(x => Related.Contains(x.InternalName))
            .Select(x => $"{x.InternalName} {x.Version}{(x.IsLoaded ? "" : " (off)")}");
        string[] lines =
        [
            $"{Name} {Assembly.GetExecutingAssembly().GetName().Version}, Dalamud {typeof(IDalamudPluginInterface).Assembly.GetName().Version}, {Svc.ClientState.ClientLanguage}",
            $"Plugins: {string.Join(", ", plugins)}",
            $"Answers for Knightshopper: {this.AnswersForKnightshopper}",
            $"Shops: {this.Shops.Summary}",
            $"Area: {this.Character.Territory}, {this.Character.Position:F1}",
            $"Now: {(current is null ? "nothing" : $"{current.State}, {current.Index} of {current.Total}, item {current.ItemId}, {current.Message}")}",
            $"Last: {(last is null ? "nothing" : $"{last.State} for {last.By}, {last.Index} of {last.Total}, item {last.ItemId}, {last.Message}")}",
            $"Can start: {this.FindProblem([]) ?? "yes"}",
            $"Last failure of Tireless Navigation: {this.Navigation.DescribeFailure()}",
            $"Last menu: {this.floor.LastMenu}",
            $"Last different price: {this.windows.OtherPrice}",
            $"Shop windows now: {ShopWindows.Describe()}",
            $"Shop window when it was last closed: {this.windows.LastSeen}",
            "Log:",
            .. this.Journal.Lines.TakeLast(80).Select(x => $"{x.Time:HH:mm:ss} {x.Text}"),
        ];
        return string.Join("\n", lines);
    }

    public void Dispose()
    {
        Svc.Framework.Update -= this.OnUpdate;
        Svc.ClientState.Logout -= this.OnLogout;
        Svc.PluginInterface.ActivePluginsChanged -= this.OnPluginsChanged;
        this.Desk.Abort("Tireless Shopper was switched off.");
        this.endpoints.Dispose();
    }

    private static Diary OpenDiary()
    {
        var folder = Svc.PluginInterface.GetPluginConfigDirectory();
        Directory.CreateDirectory(folder);
        return new Diary(Path.Combine(folder, "bought.jsonl"));
    }

    private void OnUpdate(IFramework framework)
    {
        // Dalamud doesn't tell when a plugin was uninstalled, only when it was switched off.
        if (DateTime.UtcNow > this.nextLook)
        {
            this.nextLook = DateTime.UtcNow.AddSeconds(5);
            this.endpoints.Refresh();
        }

        if (!this.isLoading && this.IsLoggedIn && !Character.IsLoading)
        {
            this.isLoading = true;
            this.Shops.Load();
        }

        this.Desk.Update();
    }

    private void OnLogout(int type, int code) => this.Desk.Abort("You logged out.");

    private void OnPluginsChanged(IActivePluginsChangedEventArgs args)
    {
        Ipc.PluginsChanged();
        this.endpoints.Refresh();
    }

    private void OnBought(Receipt receipt, string by)
    {
        try
        {
            this.Diary.Add(new DiaryEntry(
                receipt.Time, receipt.ItemId, receipt.Item, receipt.Count,
                [.. receipt.Paid.Select(x => new DiaryPrice(this.Market!.Name(x.Item), x.Item, x.Amount))], receipt.Vendor, receipt.Zone, by));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not being able to write it down is no reason to stop, or worse, to buy it again.
            Svc.Log.Error(e, "The purchase can't be written down");
        }
    }
}
