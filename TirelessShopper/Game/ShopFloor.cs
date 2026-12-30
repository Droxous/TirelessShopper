using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using TirelessShopper.Core;
using TirelessShopper.Plugins;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace TirelessShopper.Game;

/// <summary>Carries out the steps of a trip in the game. Framework thread only.</summary>
internal sealed unsafe class ShopFloor(Navigation navigation, ShopWindows windows) : IShopFloor
{
    /// <summary>Closer than this, in yalms, nobody has to walk.</summary>
    private const float Near = 3.5f;

    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(400);

    /// <summary>Entries that led to the wrong shop, with the number of menus before them.</summary>
    private readonly HashSet<(int Menu, int Entry)> tried = [];
    private Counter? counter;
    private int menus;
    private int stepsTaken;
    private DateTime nextAnswer;
    private (string[] Shown, IReadOnlyList<MenuStep> Steps, int Menu, int Entry)? picked;

    /// <summary>The last menu, and which entry was taken, for the problem report.</summary>
    public string LastMenu { get; private set; } = "none";

    public string? Obstacle => Character.Obstacle;

    public bool IsLoading => Character.IsLoading;

    public bool IsWayTaken => navigation.IsUsedByOthers;

    public bool IsWalking => navigation.IsWalking;

    public bool IsMapBuilding => navigation.IsMapBuilding;

    public string? WayProblem => navigation.Problem;

    public bool HasNoWay => navigation.HasNoRoute;

    public bool HasShopOpen => ShopWindows.IsShopOpen;

    public bool IsClosed => !this.IsWalking && !ShopWindows.IsAnythingOpen && !Character.IsOccupied;

    public Task<int> FindClosest(IReadOnlyList<Spot> spots, CancellationToken token) => navigation.FindClosest(spots, token);

    public bool IsAt(Spot spot)
    {
        if (Svc.ClientState.TerritoryType != spot.Territory || Svc.Objects.LocalPlayer is not { } player)
            return false;
        // Where the vendor really stands counts more than what the files say.
        var place = Find(spot.VendorId)?.Position ?? spot.Position;
        return Vector3.Distance(place, player.Position) <= Near;
    }

    public void GoTo(Spot spot) => navigation.GoTo(spot);

    public void Halt() => navigation.Stop();

    public bool Talk(uint vendor)
    {
        if (Find(vendor) is not { } someone)
            return false;
        if (Character.IsMounted)
        {
            Character.Dismount();
            return true;
        }

        (this.stepsTaken, this.menus) = (0, 0);
        TargetSystem.Instance()->InteractWithObject((GameObject*)someone.Address, false);
        return true;
    }

    public void Steer(Counter wanted)
    {
        if (this.counter != wanted)
        {
            this.StartOver();
            this.counter = wanted;
        }

        if (DateTime.UtcNow < this.nextAnswer)
            return;
        this.nextAnswer = DateTime.UtcNow + Between;
        if (GameUi.AdvanceDialogue() || GameUi.MenuEntries() is not { Length: > 0 } shown)
            return;
        if (this.TakeHandler(wanted))
            return;

        // The first step is only in a menu when the vendor has several things to offer, and those are found above.
        IReadOnlyList<MenuStep> left = [.. wanted.Path.Skip(wanted.Path.Count > 1 ? Math.Max(this.stepsTaken, 1) : 0)];
        var entry = MenuGuide.Pick(shown, left, this.TriedIn(this.menus));
        this.LastMenu = $"{string.Join(" | ", shown)} -> {entry}";
        if (entry < 0 || !GameUi.Pick(entry))
            return;
        this.picked = (shown, left, this.menus++, entry);
        if (this.stepsTaken < wanted.Path.Count - 1)
            this.stepsTaken++;
    }

    public void StartOver()
    {
        this.tried.Clear();
        this.picked = null;
        this.counter = null;
    }

    public bool TryOtherEntry(Counter wanted)
    {
        if (this.counter != wanted || this.picked is not { } last)
            return false;
        this.tried.Add((last.Menu, last.Entry));
        return MenuGuide.Pick(last.Shown, last.Steps, this.TriedIn(last.Menu)) >= 0;
    }

    public Sight Look(Shop shop, Offer offer, out IReadOnlyList<Price> costs) => windows.Look(shop, offer, out costs);

    public bool Order(Shop shop, Offer offer, long purchases) => windows.Order(shop, offer, purchases);

    public void Confirm(Offer offer) => windows.Confirm(offer);

    public void Close() => windows.Close();

    public void CloseAll() => windows.CloseAll();

    private HashSet<int> TriedIn(int menu) => [.. this.tried.Where(x => x.Menu == menu).Select(x => x.Entry)];

    private static IGameObject? Find(uint vendor)
    {
        if (Svc.Objects.LocalPlayer is not { } player)
            return null;
        return Svc.Objects.Where(x => x.BaseId == vendor && x.IsTargetable && x.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc)
            .MinBy(x => Vector3.Distance(x.Position, player.Position));
    }

    /// <summary>When the menu is the game's own, it knows the number behind each entry, so no text has to match.</summary>
    private bool TakeHandler(Counter wanted)
    {
        var selector = EventHandlerSelector.Instance();
        if (selector == null || selector->Target == null || selector->AddonId == 0 || selector->AddonId != GameUi.MenuId())
            return false;
        var most = Math.Min(selector->OptionsCount, selector->Options.Length);
        for (var i = 0; i < most; i++)
        {
            var handler = selector->Options[i].Handler;
            if (handler == null)
                continue;
            for (var step = 0; step < wanted.Path.Count; step++)
            {
                if (handler->Info.EventId.Id != wanted.Path[step].Handler)
                    continue;
                this.LastMenu = $"{most} entries of the game -> {i} ({wanted.Path[step].Handler:X})";
                this.stepsTaken = step + 1;
                EventFramework.Instance()->InteractWithHandlerFromSelector(i);
                return true;
            }
        }

        return false;
    }
}
