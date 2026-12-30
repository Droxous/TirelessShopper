using System.Numerics;

namespace TirelessShopper.Core;

/// <summary>Decides where to go next.</summary>
public static class Route
{
    /// <summary>The spots that sell most of what is left. Fewer stops are quicker than closer ones.</summary>
    public static IReadOnlyList<Spot> Candidates(IEnumerable<PlanLine> left, IReadOnlySet<Spot> givenUp) =>
        left.SelectMany(x => x.Places.Select(y => y.Spot).Distinct())
            .Where(x => !givenUp.Contains(x))
            .GroupBy(x => x)
            .GroupBy(x => x.Count())
            .MaxBy(x => x.Key)?
            .Select(x => x.Key)
            .ToList() ?? [];

    /// <summary>
    /// The stops as they will probably be, for the preview. On the way Tireless Navigation decides between vendors
    /// that sell the same, so it can turn out a little different.
    /// </summary>
    public static IReadOnlyList<(Spot Spot, IReadOnlyList<PlanLine> Lines)> Preview(Plan plan, uint territory, Vector3 position)
    {
        var stops = new List<(Spot, IReadOnlyList<PlanLine>)>();
        List<PlanLine> left = [.. plan.ToBuy];
        while (left.Count > 0)
        {
            var spots = Candidates(left, new HashSet<Spot>());
            if (spots.Count == 0)
                break;
            var next = spots[Guess(spots, territory, position)];
            var here = left.Where(x => x.Places.Any(y => y.Spot == next)).ToList();
            stops.Add((next, here));
            left.RemoveAll(here.Contains);
            (territory, position) = (next.Territory, next.Position);
        }

        return stops;
    }

    /// <summary>Without Tireless Navigation's answer: the nearest one here, or else the first one anywhere.</summary>
    public static int Guess(IReadOnlyList<Spot> spots, uint territory, Vector3 position)
    {
        var best = -1;
        for (var i = 0; i < spots.Count; i++)
        {
            if (best < 0 || Rank(spots[i]).CompareTo(Rank(spots[best])) < 0)
                best = i;
        }

        return best;

        (bool, uint, float) Rank(Spot spot) =>
            spot.Territory == territory ? (false, 0, Vector3.Distance(spot.Position, position)) : (true, spot.Territory, 0);
    }
}
