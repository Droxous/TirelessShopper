namespace TirelessShopper.Core;

/// <summary>Which plugins may buy something.</summary>
public sealed class Callers
{
    /// <summary>The internal names of the player's other plugins that buy things. They may do so until the player forbids it.</summary>
    public static readonly string[] Known = ["Tireless", "TirelessDuty"];

    public HashSet<string> Allowed { get; set; } = [.. Known];

    /// <summary>Those that asked, but weren't allowed to. The settings offer to allow them.</summary>
    public HashSet<string> Refused { get; set; } = [];

    /// <summary>Notes who asks in vain.</summary>
    public bool Check(string? plugin)
    {
        if (string.IsNullOrEmpty(plugin))
            return false;
        if (this.Allowed.Contains(plugin))
            return true;
        this.Refused.Add(plugin);
        return false;
    }

    public void Allow(string plugin)
    {
        this.Allowed.Add(plugin);
        this.Refused.Remove(plugin);
    }

    public void Forbid(string plugin) => this.Allowed.Remove(plugin);
}
