using System.Numerics;

namespace TirelessShopper.Core;

/// <summary>What the logged in character has and may do.</summary>
public interface ICharacter
{
    /// <summary>Everything carried or worn, in normal and high quality.</summary>
    long Owned(uint item);

    long Balance(uint currencyItem);

    int FreeSlots { get; }

    /// <summary>How many more fit onto the stacks that are there already.</summary>
    long RoomInStacks(uint item);

    bool IsQuestDone(uint quest);

    /// <summary>Null while the game hasn't loaded the achievements.</summary>
    bool? HasAchievement(uint achievement);

    byte Company { get; }

    byte CompanyRank { get; }

    bool IsFestivalOn(uint festival);

    uint Territory { get; }

    Vector3 Position { get; }

    string QuestName(uint quest);

    string AchievementName(uint achievement);
}

public static class Access
{
    /// <summary>Why the character can't buy it there, or null.</summary>
    public static string? FindLock(Place place, ICharacter character) => FindLock(place.Shop, place.Offer, place.Counter, character);

    public static string? FindLock(Shop shop, Offer offer, Counter counter, ICharacter character)
    {
        if (shop.Company != 0 && shop.Company != character.Company)
            return character.Company == 0 ? "You aren't in a Grand Company." : "Another Grand Company sells it.";
        if (offer.Rank > character.CompanyRank)
            return "Your rank in the Grand Company is too low.";
        if (shop.Festival != 0 && !character.IsFestivalOn(shop.Festival))
            return "It is only sold during a seasonal event.";
        foreach (var quest in shop.Quests.Concat(offer.Quests).Concat(counter.Quests))
        {
            if (!character.IsQuestDone(quest))
                return $"It needs the quest \"{character.QuestName(quest)}\".";
        }

        // When the game doesn't know yet, the shop itself shows whether it is there.
        return offer.Achievement != 0 && character.HasAchievement(offer.Achievement) == false
            ? $"It needs the achievement \"{character.AchievementName(offer.Achievement)}\"."
            : null;
    }
}
