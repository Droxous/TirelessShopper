namespace TirelessShopper.Core;

public enum Verdict
{
    /// <summary>It may still arrive.</summary>
    Waiting,
    Arrived,

    /// <summary>Less came than was ordered.</summary>
    Partly,

    /// <summary>Neither the bags nor the balance changed.</summary>
    Nothing,

    /// <summary>The money is gone, but nothing came. Buying it again could pay twice.</summary>
    PaidOnly,
}

/// <summary>What the bags and the balance were at some moment.</summary>
public readonly record struct Count(long Items, long Balance);

/// <summary>Tells from the bags whether a purchase went through. The shop's own word isn't enough.</summary>
public static class BuyCheck
{
    public static Verdict Judge(Count before, Count now, long ordered, bool isOver)
    {
        var came = now.Items - before.Items;
        if (came >= ordered)
            return Verdict.Arrived;
        if (!isOver)
            return Verdict.Waiting;
        if (came > 0)
            return Verdict.Partly;
        return now.Balance < before.Balance ? Verdict.PaidOnly : Verdict.Nothing;
    }
}
