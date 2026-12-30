using Dalamud.Configuration;
using TirelessShopper.Core;

namespace TirelessShopper;

public sealed class Configuration : IPluginConfiguration, ILimits
{
    public int Version { get; set; } = 1;

    public List<ShoppingList> Lists { get; set; } = [];

    /// <summary>What to be left with, by the item that is the currency.</summary>
    public Dictionary<uint, long> Minimums { get; set; } = [];

    /// <summary>The most to spend on one trip. Without an entry there is no limit.</summary>
    public Dictionary<uint, long> TripLimits { get; set; } = [];

    /// <summary>Null until the player changes it, and then Tireless and Tireless Duty are only on it when the player wants that.</summary>
    public List<string>? AllowedPlugins { get; set; }

    /// <summary>When the currency that another plugin asks for doesn't work out, another one is used.</summary>
    public bool UseOtherCurrencies { get; set; } = true;

    /// <summary>Answers the calls to Knightshopper while that isn't installed.</summary>
    public bool AnswerForKnightshopper { get; set; } = true;

    public static Configuration Load()
    {
        try
        {
            return Svc.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        }
        catch (Exception e)
        {
            Svc.Log.Error(e, "The settings can't be read, so the defaults are used");
            return new Configuration();
        }
    }

    public long Keep(uint currencyItem) => this.Minimums.GetValueOrDefault(currencyItem);

    public long? PerTrip(uint currencyItem) => this.TripLimits.TryGetValue(currencyItem, out var most) ? most : null;

    public void Save() => Svc.PluginInterface.SavePluginConfig(this);
}
