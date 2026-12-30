using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using TirelessShopper.Core;
using Achievements = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace TirelessShopper.Game;

/// <summary>The logged in character. Framework thread only.</summary>
internal sealed unsafe class Character(ShopData shops) : ICharacter
{
    private const uint DismountAction = 23;

    private static readonly InventoryType[] Bags = [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    public static bool IsLoggedIn => Svc.ClientState.IsLoggedIn;

    public static bool IsLoading => Svc.Condition[ConditionFlag.BetweenAreas] || Svc.Condition[ConditionFlag.BetweenAreas51] || Svc.Objects.LocalPlayer is null;

    public static bool InDuty => Svc.Condition[ConditionFlag.BoundByDuty] || Svc.Condition[ConditionFlag.BoundByDuty56] || Svc.Condition[ConditionFlag.BoundByDuty95];

    public static bool IsMounted => Svc.Condition[ConditionFlag.Mounted];

    /// <summary>Talking to someone, or in a shop.</summary>
    public static bool IsOccupied => Svc.Condition[ConditionFlag.OccupiedInEvent] || Svc.Condition[ConditionFlag.OccupiedInQuestEvent] ||
        Svc.Condition[ConditionFlag.Occupied] || Svc.Condition[ConditionFlag.Occupied33] || Svc.Condition[ConditionFlag.Occupied39];

    /// <summary>What keeps the character from shopping, or null.</summary>
    public static string? Obstacle =>
        Svc.Condition[ConditionFlag.InCombat] ? "You are in a fight."
        : Svc.Condition[ConditionFlag.Unconscious] ? "Your character is down."
        : Svc.Condition[ConditionFlag.OccupiedInCutSceneEvent] || Svc.Condition[ConditionFlag.WatchingCutscene] || Svc.Condition[ConditionFlag.WatchingCutscene78] ? "A cutscene is playing."
        : Svc.Condition[ConditionFlag.Crafting] || Svc.Condition[ConditionFlag.PreparingToCraft] || Svc.Condition[ConditionFlag.ExecutingCraftingAction] ? "You are crafting."
        : Svc.Condition[ConditionFlag.Gathering] || Svc.Condition[ConditionFlag.Fishing] ? "You are gathering."
        : Svc.Condition[ConditionFlag.OccupiedSummoningBell] ? "You are at a summoning bell."
        : Svc.Condition[ConditionFlag.TradeOpen] ? "You are trading."
        : null;

    public int FreeSlots => (int)InventoryManager.Instance()->GetEmptySlotsInBag();

    public byte Company => PlayerState.Instance()->GrandCompany;

    public byte CompanyRank => PlayerState.Instance()->GetGrandCompanyRank();

    public uint Territory => Svc.ClientState.TerritoryType;

    public Vector3 Position => Svc.Objects.LocalPlayer?.Position ?? default;

    public static void Dismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, DismountAction);

    public long Owned(uint item)
    {
        if (this.IsCurrency(item))
            return this.Balance(item);
        // Tireless counts what is worn, too, so the totals have to mean the same.
        var bags = InventoryManager.Instance();
        return bags->GetInventoryItemCount(item) + bags->GetInventoryItemCount(item, true);
    }

    public long Balance(uint currencyItem)
    {
        var bags = InventoryManager.Instance();
        switch (currencyItem)
        {
            case Currencies.Gil:
                return bags->GetGil();
            case 20 or 21 or 22:
                return bags->GetCompanySeals((byte)(currencyItem - 19));
            case 25:
                return bags->GetWolfMarks();
            case 27:
                return bags->GetAlliedSeals();
            case 29:
                return bags->GetGoldSaucerCoin();
        }

        if (shops.Market?.Tomestones.Contains(currencyItem) == true)
            return bags->GetTomestoneCount(currencyItem);
        var currencies = CurrencyManager.Instance();
        return currencies != null && currencies->HasItem(currencyItem) ? currencies->GetItemCount(currencyItem) : bags->GetInventoryItemCount(currencyItem);
    }

    public long RoomInStacks(uint item)
    {
        var most = shops.Market?.Item(item).StackSize ?? 1;
        if (most <= 1)
            return 0;
        long room = 0;
        foreach (var bag in Bags)
        {
            var container = InventoryManager.Instance()->GetInventoryContainer(bag);
            for (var i = 0; container != null && i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId == item && slot->Flags == InventoryItem.ItemFlags.None)
                    room += Math.Max(0, most - slot->Quantity);
            }
        }

        return room;
    }

    public bool IsQuestDone(uint quest) => QuestManager.IsQuestComplete(quest);

    public bool? HasAchievement(uint achievement)
    {
        var achievements = Achievements.Instance();
        return achievements == null || !achievements->IsLoaded() ? null : achievements->IsComplete((int)achievement);
    }

    public bool IsFestivalOn(uint festival)
    {
        foreach (var active in GameMain.Instance()->ActiveFestivals)
        {
            if (active.Id == festival)
                return true;
        }

        return false;
    }

    public string QuestName(uint quest) => Svc.Data.GetExcelSheet<Quest>().GetRowOrDefault(quest)?.Name.ExtractText().Trim('\ue0be', '\ue0bf', ' ') is { Length: > 0 } name ? name : $"number {quest}";

    public string AchievementName(uint achievement) =>
        Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Achievement>().GetRowOrDefault(achievement)?.Name.ExtractText() ?? $"number {achievement}";

    private bool IsCurrency(uint item) => Currencies.Of(item, shops.Market?.Tomestones ?? []) is not null;
}
