using System.Numerics;
using Dalamud.Plugin.Ipc;
using TirelessShopper.Core;

namespace TirelessShopper.Plugins;

/// <summary>Travels with Tireless Navigation. It answers under the name of the plugin it comes from.</summary>
internal sealed class Navigation
{
    public const string PluginName = "TirelessNavigation";
    private const string Prefix = "MappingTheRealm.";

    /// <summary>Zero lets it choose how close to get to someone to talk to them.</summary>
    private const float Reach = 0;

    /// <summary>Its own options. They are matched by name, and what is missing stays as the player set it up there.</summary>
    private sealed record MovementOptions
    {
        public bool? ReplaceOwnRoute { get; init; } = true;

        public bool? LandAndDismount { get; init; } = true;
    }

    private readonly ICallGateSubscriber<bool> isReady = Gate<bool>("IsReady");
    private readonly ICallGateSubscriber<bool> isOwn = Gate<bool>("IsPathingForCaller");
    private readonly ICallGateSubscriber<bool> isPathing = Gate<bool>("IsPathing");
    private readonly ICallGateSubscriber<(string Code, string Message, string Report)> failure = Gate<(string, string, string)>("GetLastRouteFailure");
    private readonly ICallGateSubscriber<(uint Territory, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress)> mapStatus =
        Gate<(uint, bool, bool, bool, bool, float)>("GetMeshStatus");
    private readonly ICallGateSubscriber<object> stop = Gate<object>("Stop");
    private readonly ICallGateSubscriber<uint, Vector3, uint, float, MovementOptions?, Task> toObject =
        Svc.PluginInterface.GetIpcSubscriber<uint, Vector3, uint, float, MovementOptions?, Task>(Prefix + "PathToInteractable");
    private readonly ICallGateSubscriber<(uint TerritoryId, Vector3 Position)[], CancellationToken, Task<int>> closest =
        Svc.PluginInterface.GetIpcSubscriber<(uint TerritoryId, Vector3 Position)[], CancellationToken, Task<int>>(Prefix + "FindClosestDestination");

    private Task? route;

    /// <summary>Why nothing can be reached now, or null.</summary>
    public string? FindProblem()
    {
        if (!Ipc.IsLoaded(PluginName) && !Ipc.IsLoaded("MappingTheRealm"))
            return "Tireless Navigation isn't installed or is switched off. Tireless Shopper can't travel without it.";
        if (!this.isReady.HasFunction || !this.toObject.HasFunction)
            return "Tireless Navigation doesn't answer. Update it.";
        if (!Ipc.Ask(this.isReady.InvokeFunc, false))
            return "Tireless Navigation isn't ready yet.";
        return this.IsUsedByOthers ? "Tireless Navigation is walking for someone else." : null;
    }

    public bool IsWalking => this.route is { IsCompleted: false };

    public bool IsMapBuilding => Ipc.Ask(this.mapStatus.InvokeFunc, default) is { IsBuilding: true, GroundReady: false };

    /// <summary>Another plugin or the player travels with it.</summary>
    public bool IsUsedByOthers => Ipc.Ask(this.isPathing.InvokeFunc, false) && !Ipc.Ask(this.isOwn.InvokeFunc, false);

    /// <summary>Why the last way didn't work, or null.</summary>
    public string? Problem =>
        this.route is null ? "Tireless Navigation doesn't answer." :
        this.route.IsCompletedSuccessfully ? null :
        this.route.IsCanceled ? "The way was stopped." :
        this.route.Exception?.GetBaseException().Message ?? "The way isn't over yet.";

    /// <summary>The last way failed because there is none for this character. Everything else can work the next time.</summary>
    public bool HasNoRoute => this.route?.Exception?.GetBaseException().Data["MappingTheRealm.Code"] is "NoRoute" or "AccessDenied";

    public Task<int> FindClosest(IReadOnlyList<Spot> spots, CancellationToken token) =>
        Ipc.Ask(() => this.closest.InvokeFunc([.. spots.Select(x => (x.Territory, x.Position))], token), null!)
        ?? Task.FromException<int>(new InvalidOperationException("Tireless Navigation doesn't answer."));

    public void GoTo(Spot spot)
    {
        this.route = Ipc.Ask<Task?>(() => this.toObject.InvokeFunc(spot.Territory, spot.Position, spot.VendorId, Reach, new MovementOptions()), null);
        // Someone has to look at the exception of a way that nobody asks about anymore.
        this.route?.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>Only ever stops what was started from here.</summary>
    public void Stop()
    {
        if (this.IsWalking && Ipc.Ask(this.isOwn.InvokeFunc, false))
            Ipc.Tell(this.stop.InvokeAction);
        this.route = null;
    }

    public string DescribeFailure()
    {
        var last = Ipc.Ask(this.failure.InvokeFunc, default);
        return string.IsNullOrEmpty(last.Message) ? "none" : $"{last.Code}: {last.Message}\n{last.Report}";
    }

    private static ICallGateSubscriber<T> Gate<T>(string name) => Svc.PluginInterface.GetIpcSubscriber<T>(Prefix + name);
}
