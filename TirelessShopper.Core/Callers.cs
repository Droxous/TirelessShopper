namespace TirelessShopper.Core;

/// <summary>Which plugins may buy something.</summary>
public sealed class Callers
{
    /// <summary>The internal name of Tireless.</summary>
    public const string Tireless = "Tireless";

    public HashSet<string> Allowed { get; set; } = [Tireless];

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
