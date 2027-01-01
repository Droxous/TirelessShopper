using System.Numerics;
using System.Text.Json;
using Dalamud.Plugin.Ipc;
using TirelessShopper.Core;

namespace TirelessShopper.Plugins;

using VendorAnswer = (uint VendorId, uint ShopId, uint ActorId, uint TerritoryId, Vector3 Position, int SubCurrency)?;

/// <summary>
/// What other plugins can ask of this one, under "TirelessShopper.". While Knightshopper isn't switched on the same calls are
/// answered under its name too, with the types that it documents, so Tireless buys here without a change.
/// </summary>
internal sealed class Endpoints : IDisposable
{
    public const string Knightshopper = "Knightshopper";
    private const string Own = "TirelessShopper";
    private const int OwnVersion = 3;

    /// <summary>The version of Knightshopper's calls that brought the last one of those answered here.</summary>
    private const int KnightshopperVersion = 7;

    /// <summary>What is answered in its place.</summary>
    private static readonly string[] Calls =
    [
        "ApiVersion", "IsBusy", "Purchase.StartItems", "Purchase.StartItemFromVendor", "Purchase.GetStatus", "Purchase.IsRunning", "Purchase.Cancel", "Vendor.FindClosestVendor",
    ];

    /// <summary>Knightshopper may still be starting. Calls that somebody left behind aren't respected any longer than this.</summary>
    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(30);

    /// <summary>Since when somebody else answers although Knightshopper isn't on.</summary>
    private DateTime? takenSince;

    private readonly App app;
    private readonly List<ICallGateProvider> own = [];
    private readonly List<ICallGateProvider> forKnightshopper = [];
    private readonly ICallGateProvider<Guid, int, string, object> finished;
    private readonly ICallGateProvider<Guid, int, string, object> finishedForKnightshopper;
    private readonly ICallGateSubscriber<uint, bool, long> stored = Svc.PluginInterface.GetIpcSubscriber<uint, bool, long>("MogVault.GetItemCount");

    public Endpoints(App app)
    {
        this.app = app;
        this.finished = Svc.PluginInterface.GetIpcProvider<Guid, int, string, object>($"{Own}.Purchase.Finished");
        this.finishedForKnightshopper = Svc.PluginInterface.GetIpcProvider<Guid, int, string, object>($"{Knightshopper}.Purchase.Finished");
        this.Register(this.own, Own, OwnVersion, _ => 0);
        this.RegisterLists();
        this.RegisterExact();
        app.Desk.Operations.Finished += this.OnFinished;
        this.Refresh();
    }

    public static bool IsKnightshopperOn => Svc.PluginInterface.InstalledPlugins.Any(x => x.InternalName == Knightshopper && x.IsLoaded);

    public bool AnswersForKnightshopper => this.forKnightshopper.Count > 0;

    /// <summary>To be called when plugins or the settings change, and every few seconds because not every change is told.</summary>
    public void Refresh()
    {
        if (!this.app.Config.AnswerForKnightshopper || IsKnightshopperOn)
        {
            this.takenSince = null;
            this.Withdraw();
            return;
        }

        var answered = Calls.Count(IsAnswered);
        if (this.AnswersForKnightshopper)
        {
            // A Knightshopper that ends takes its calls away only after it counts as switched off, and these went with them.
            if (answered == Calls.Length)
                return;
            this.forKnightshopper.Clear();
        }
        else if (answered > 0)
        {
            this.takenSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - this.takenSince < StartLimit)
                return;
        }

        this.takenSince = null;
        this.Register(this.forKnightshopper, Knightshopper, KnightshopperVersion, this.CountElsewhere);
    }

    public void Dispose()
    {
        this.app.Desk.Operations.Finished -= this.OnFinished;
        Remove(this.own);
        this.Withdraw();
    }

    private static bool IsAnswered(string call) => Svc.PluginInterface.GetIpcSubscriber<object>($"{Knightshopper}.{call}").HasFunction;

    private static T OnFramework<T>(Func<T> call) =>
        Svc.Framework.IsInFrameworkUpdateThread ? call() : Svc.Framework.RunOnFrameworkThread(call).GetAwaiter().GetResult();

    private static void Remove(List<ICallGateProvider> gates)
    {
        foreach (var gate in gates)
            gate.UnregisterFunc();
        gates.Clear();
    }

    private void Withdraw()
    {
        // When Knightshopper runs by now, its calls are its own, so they aren't taken away from it.
        if (!IsKnightshopperOn)
            Remove(this.forKnightshopper);
        this.forKnightshopper.Clear();
    }

    private void Register(List<ICallGateProvider> list, string prefix, int version, Func<uint, long> elsewhere)
    {
        var plugins = Svc.PluginInterface;

        var apiVersion = plugins.GetIpcProvider<int>($"{prefix}.ApiVersion");
        apiVersion.RegisterFunc(() => version);

        var isBusy = plugins.GetIpcProvider<bool>($"{prefix}.IsBusy");
        isBusy.RegisterFunc(() => OnFramework(() => this.app.IsBusy));

        var startItems = plugins.GetIpcProvider<int, (uint, uint)[], (int, Guid, string)>($"{prefix}.Purchase.StartItems");
        startItems.RegisterFunc((currency, items) => this.Ask(CallerOf(startItems), Known(currency), items, null, elsewhere));

        var startItem = plugins.GetIpcProvider<int, uint, uint, uint, (int, Guid, string)>($"{prefix}.Purchase.StartItemFromVendor");
        startItem.RegisterFunc((currency, item, quantity, vendor) => this.Ask(CallerOf(startItem), Known(currency), [(item, quantity)], vendor, elsewhere));

        var getStatus = plugins.GetIpcProvider<Guid, (int, int, int, uint, string)>($"{prefix}.Purchase.GetStatus");
        getStatus.RegisterFunc(id => OnFramework(() => this.app.Desk.Operations.Find(id) is { } found
            ? ((int)found.State, found.Index, found.Total, found.ItemId, found.Message)
            : ((int)OperationState.Unknown, 0, 0, 0u, "This purchase isn't known.")));

        var isRunning = plugins.GetIpcProvider<Guid, bool>($"{prefix}.Purchase.IsRunning");
        isRunning.RegisterFunc(id => OnFramework(() => this.app.Desk.Operations.Find(id) is { IsOver: false }));

        var cancel = plugins.GetIpcProvider<Guid, bool>($"{prefix}.Purchase.Cancel");
        cancel.RegisterFunc(id => OnFramework(() => this.app.Desk.Cancel(id)));

        var findVendor = plugins.GetIpcProvider<int, uint, int, CancellationToken, Task<VendorAnswer>>($"{prefix}.Vendor.FindClosestVendor");
        findVendor.RegisterFunc((currency, item, subCurrency, token) => this.FindVendor(Known(currency), item, subCurrency, token));

        list.AddRange([apiVersion, isBusy, startItems, startItem, getStatus, isRunning, cancel, findVendor]);

        // Knightshopper doesn't know "any currency", so nothing else is made of it under its name.
        int Known(int currency) => currency == Desk.AnyCurrency && prefix != Own ? int.MinValue : currency;

        static string? CallerOf(ICallGateProvider gate) => gate.GetContext()?.SourcePlugin?.InternalName;
    }

    /// <summary>The player's own lists. Those of Knightshopper work differently, so they aren't answered under its name.</summary>
    private void RegisterLists()
    {
        var getLists = Svc.PluginInterface.GetIpcProvider<(Guid, string)[]>($"{Own}.GetLists");
        getLists.RegisterFunc(() => OnFramework(() => this.app.Config.Lists.Select(x => (x.Id, x.Name)).ToArray()));

        var startList = Svc.PluginInterface.GetIpcProvider<Guid, (int, Guid, string)>($"{Own}.Purchase.StartList");
        startList.RegisterFunc(id =>
        {
            var plugin = startList.GetContext()?.SourcePlugin?.InternalName;
            return OnFramework(() =>
            {
                var (result, purchase, message) = this.app.Desk.Ask(plugin, this.app.Config.Lists.Find(x => x.Id == id));
                return ((int)result, purchase, message);
            });
        });

        this.own.AddRange([getLists, startList]);
    }

    /// <summary>Knightshopper knows no such call, because it never pays with anything else.</summary>
    private void RegisterExact()
    {
        var start = Svc.PluginInterface.GetIpcProvider<int, (uint, uint)[], (int, Guid, string)>($"{Own}.Purchase.StartItemsExactly");
        start.RegisterFunc((currency, items) => this.Ask(start.GetContext()?.SourcePlugin?.InternalName, currency, items, null, _ => 0, isExact: true));
        this.own.Add(start);
    }

    private (int, Guid, string) Ask(string? plugin, int currency, (uint Item, uint Quantity)[]? items, uint? vendor, Func<uint, long> elsewhere, bool isExact = false) =>
        OnFramework(() =>
        {
            (uint Item, uint Quantity)[]? wanted = items;
            if (items is { Length: > 0 } && items.All(x => x is { Item: > 0, Quantity: > 0 }))
            {
                wanted = [.. items.Select(x => (x.Item, Quantity: (uint)Math.Max(0, x.Quantity - elsewhere(x.Item)))).Where(x => x.Quantity > 0)];
            }

            var (result, id, message) = this.app.Desk.Ask(plugin, currency, wanted, vendor, isExact);
            return ((int)result, id, message);
        });

    private async Task<VendorAnswer> FindVendor(int currency, uint item, int subCurrency, CancellationToken token)
    {
        var isAny = currency == Desk.AnyCurrency;
        if ((!isAny && !Enum.IsDefined((Currency)currency)) || item == 0)
            return null;

        var tomestones = this.app.Market?.Tomestones ?? [];
        IReadOnlyList<uint> kinds = isAny ? [] : Currencies.Items((Currency)currency, tomestones);
        if (subCurrency < -1 || subCurrency >= kinds.Count)
            return null;
        uint? payment = subCurrency < 0 ? null : kinds[subCurrency];
        try
        {
            var search = await Svc.Framework.RunOnTick(() => this.app.Desk.FindQuickest(new Want(item, 1, isAny ? null : (Currency)currency), payment, token), cancellationToken: token).ConfigureAwait(false);
            if (search is not { } place)
                return null;
            var kind = kinds.ToList().FindIndex(x => place.Offer.Costs.Any(y => y.Item == x));
            return (place.Spot.VendorId, place.Shop.Id, place.Spot.VendorId, place.Spot.Territory, place.Spot.Position, kind);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Svc.Log.Warning(e, $"The quickest vendor for {item} can't be found");
            return null;
        }
    }

    /// <summary>
    /// Knightshopper has a setting that counts what is stored with MogVault toward the total. Tireless reads it from the old
    /// settings and adds that number to what it asks for. It is taken off again here, because only the bags are counted.
    /// </summary>
    private long CountElsewhere(uint item)
    {
        try
        {
            var settings = Path.Combine(Svc.PluginInterface.ConfigFile.DirectoryName ?? "", $"{Knightshopper}.json");
            if (!File.Exists(settings))
                return 0;
            using var json = JsonDocument.Parse(File.ReadAllText(settings));
            return json.RootElement.TryGetProperty("UseMogVaultForTotalAmounts", out var value) && value.ValueKind == JsonValueKind.True
                ? Math.Max(0, this.stored.InvokeFunc(item, true) - this.app.Character.Owned(item))
                : 0;
        }
        catch (Exception e)
        {
            Svc.Log.Debug(e, "What is stored elsewhere can't be told");
            return 0;
        }
    }

    private void OnFinished(Operation operation)
    {
        Send(this.finished);
        if (this.AnswersForKnightshopper)
            Send(this.finishedForKnightshopper);

        void Send(ICallGateProvider<Guid, int, string, object> gate)
        {
            try
            {
                gate.SendMessage(operation.Id, (int)operation.State, operation.Message);
            }
            catch (Exception e)
            {
                Svc.Log.Warning(e, "Another plugin failed when it was told about a purchase");
            }
        }
    }
}
