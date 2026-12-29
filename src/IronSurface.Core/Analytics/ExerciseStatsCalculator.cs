using IronSurface.Core.Models;

namespace IronSurface.Core.Analytics;

public sealed record RepPrEntry(int Reps, double BestWeightKg, DateOnly AchievedOn);

public sealed record ExerciseStats(
    double BestWeightKg,
    double BestE1rmKg,
    ExerciseSet? BestWeightSet,
    ExerciseSet? BestE1rmSet,
    double TotalVolumeKg,
    int TotalWorkingSets,
    int TotalSessions,
    DateOnly? FirstDate,
    DateOnly? LastDate,
    double E1rmTrendKgPerMonth,
    IReadOnlyList<RepPrEntry> RepRangePrs)
{
    public static ExerciseStats Empty { get; } = new(
        0, 0, null, null, 0, 0, 0, null, null, 0, Array.Empty<RepPrEntry>());
}

public static class ExerciseStatsCalculator
{
    public static ExerciseStats Calculate(IEnumerable<ExerciseSet> sets, bool includeWarmups = false)
    {
        var working = sets
            .Where(s => s.Reps > 0 && s.WeightKg >= 0 && (includeWarmups || !s.IsWarmup))
            .OrderBy(s => s.PerformedAt)
            .ToList();

        if (working.Count == 0)
            return ExerciseStats.Empty;

        ExerciseSet bestWeightSet = working[0];
        ExerciseSet bestE1rmSet = working[0];
        double bestE1rm = E1rmCalculator.Epley(working[0].WeightKg, working[0].Reps);
        double totalVolume = 0;

        var sessionDates = new HashSet<DateOnly>();
        var repBest = new Dictionary<int, (double WeightKg, DateOnly Date)>();

        foreach (var set in working)
        {
            sessionDates.Add(set.PerformedAt);
            totalVolume += set.WeightKg * set.Reps;

            if (set.WeightKg > bestWeightSet.WeightKg ||
                (Math.Abs(set.WeightKg - bestWeightSet.WeightKg) < 1e-9 && set.Reps > bestWeightSet.Reps))
            {
                bestWeightSet = set;
            }

            var e1rm = E1rmCalculator.Epley(set.WeightKg, set.Reps);
            if (e1rm > bestE1rm)
            {
                bestE1rm = e1rm;
                bestE1rmSet = set;
            }

            if (!repBest.TryGetValue(set.Reps, out var current) || set.WeightKg > current.WeightKg)
            {
                repBest[set.Reps] = (set.WeightKg, set.PerformedAt);
            }
        }

        // Linear regression of session best E1RM over days for trend (kg / 30 days)
        double trendPerMonth = 0;
        var sessionMaxE1rm = working
            .GroupBy(s => s.PerformedAt)
            .Select(g => (Date: g.Key, MaxE1rm: g.Max(s => E1rmCalculator.Epley(s.WeightKg, s.Reps))))
            .OrderBy(x => x.Date)
            .ToList();

        if (sessionMaxE1rm.Count >= 2)
        {
            var first = sessionMaxE1rm[0].Date;
            double sumX = 0, sumY = 0, sumXX = 0, sumXY = 0;
            int n = sessionMaxE1rm.Count;
            foreach (var pt in sessionMaxE1rm)
            {
                double x = pt.Date.DayNumber - first.DayNumber;
                double y = pt.MaxE1rm;
                sumX += x;
                sumY += y;
                sumXX += x * x;
                sumXY += x * y;
            }

            double denom = n * sumXX - sumX * sumX;
            if (denom > 1e-9)
            {
                double slopePerDay = (n * sumXY - sumX * sumY) / denom;
                trendPerMonth = slopePerDay * 30.0;
            }
        }

        var repPrs = repBest
            .OrderBy(kv => kv.Key)
            .Select(kv => new RepPrEntry(kv.Key, kv.Value.WeightKg, kv.Value.Date))
            .ToList();

        return new ExerciseStats(
            BestWeightKg: bestWeightSet.WeightKg,
            BestE1rmKg: bestE1rm,
            BestWeightSet: bestWeightSet,
            BestE1rmSet: bestE1rmSet,
            TotalVolumeKg: totalVolume,
            TotalWorkingSets: working.Count,
            TotalSessions: sessionDates.Count,
            FirstDate: working[0].PerformedAt,
            LastDate: working[^1].PerformedAt,
            E1rmTrendKgPerMonth: trendPerMonth,
            RepRangePrs: repPrs);
    }
}
