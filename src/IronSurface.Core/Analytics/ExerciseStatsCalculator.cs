using IronSurface.Core.Models;

namespace IronSurface.Core.Analytics;

public sealed record RepPrEntry(int Reps, double BestWeightKg, DateOnly AchievedOn);

public sealed record ExerciseStats(
    double BestWeightKg,
    ExerciseSet? BestWeightSet,
    double TotalVolumeKg,
    int TotalSets,
    int TotalSessions,
    DateOnly? FirstDate,
    DateOnly? LastDate,
    IReadOnlyList<RepPrEntry> RepRangePrs)
{
    public static ExerciseStats Empty { get; } = new(
        0, null, 0, 0, 0, null, null, Array.Empty<RepPrEntry>());
}

public static class ExerciseStatsCalculator
{
    public static ExerciseStats Calculate(IEnumerable<ExerciseSet> sets)
    {
        var valid = sets
            .Where(s => s.Reps > 0 && s.WeightKg >= 0)
            .OrderBy(s => s.PerformedAt)
            .ToList();

        if (valid.Count == 0)
            return ExerciseStats.Empty;

        ExerciseSet bestWeightSet = valid[0];
        double totalVolume = 0;

        var sessionDates = new HashSet<DateOnly>();
        var repBest = new Dictionary<int, (double WeightKg, DateOnly Date)>();

        foreach (var set in valid)
        {
            sessionDates.Add(set.PerformedAt);
            totalVolume += set.WeightKg * set.Reps;

            if (set.WeightKg > bestWeightSet.WeightKg ||
                (Math.Abs(set.WeightKg - bestWeightSet.WeightKg) < 1e-9 && set.Reps > bestWeightSet.Reps))
            {
                bestWeightSet = set;
            }

            if (!repBest.TryGetValue(set.Reps, out var current) || set.WeightKg > current.WeightKg)
            {
                repBest[set.Reps] = (set.WeightKg, set.PerformedAt);
            }
        }

        var repPrs = repBest
            .OrderBy(kv => kv.Key)
            .Select(kv => new RepPrEntry(kv.Key, kv.Value.WeightKg, kv.Value.Date))
            .ToList();

        return new ExerciseStats(
            BestWeightKg: bestWeightSet.WeightKg,
            BestWeightSet: bestWeightSet,
            TotalVolumeKg: totalVolume,
            TotalSets: valid.Count,
            TotalSessions: sessionDates.Count,
            FirstDate: valid[0].PerformedAt,
            LastDate: valid[^1].PerformedAt,
            RepRangePrs: repPrs);
    }
}
