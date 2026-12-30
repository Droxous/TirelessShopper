namespace TirelessShopper.Core;

/// <summary>Finds the entry of a menu that leads to a shop.</summary>
public static class MenuGuide
{
    /// <param name="shown">The entries on the screen.</param>
    /// <param name="steps">What is still to come on the way.</param>
    /// <param name="tried">Entries that turned out to be wrong.</param>
    /// <returns>Its place, or -1.</returns>
    public static int Pick(IReadOnlyList<string> shown, IReadOnlyList<MenuStep> steps, IReadOnlySet<int> tried)
    {
        foreach (var step in steps)
        {
            if (step.Name.Length == 0)
                continue;
            for (var i = 0; i < shown.Count; i++)
            {
                if (!tried.Contains(i) && Simplify(shown[i]).Equals(Simplify(step.Name), StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }

        if (steps.Count == 0)
            return -1;

        // The last entry leaves the menu.
        var last = shown.Count - 2;
        var guess = steps[0].Index;
        if (guess <= last && !tried.Contains(guess))
            return guess;
        if (!steps[0].IsScripted)
            return -1;
        for (var i = 0; i <= last; i++)
        {
            if (!tried.Contains(i))
                return i;
        }

        return -1;
    }

    private static string Simplify(string text) => text.Trim().TrimEnd('.', ':', '…', '。').Trim();
}
