using IronSurface.Core.Models;

namespace IronSurface.Core.Surface;

public static class SetAggregator
{
    public static IReadOnlyList<DataPoint3D> Aggregate(
        IEnumerable<ExerciseSet> rawSets,
        SurfaceOptions options)
    {
        var filtered = rawSets.Where(s =>
            s.Reps > 0 &&
            s.WeightKg >= 0 &&
            (options.IncludeWarmups || !s.IsWarmup) &&
            (!options.DateFrom.HasValue || s.PerformedAt >= options.DateFrom.Value) &&
            (!options.DateTo.HasValue || s.PerformedAt <= options.DateTo.Value) &&
            (!options.MinReps.HasValue || s.Reps >= options.MinReps.Value) &&
            (!options.MaxReps.HasValue || s.Reps <= options.MaxReps.Value))
            .ToList();

        if (filtered.Count == 0)
            return Array.Empty<DataPoint3D>();

        var minDate = filtered.Min(s => s.PerformedAt);

        var grouped = filtered
            .GroupBy(s => (s.PerformedAt, s.Reps))
            .OrderBy(g => g.Key.PerformedAt)
            .ThenBy(g => g.Key.Reps);

        var result = new List<DataPoint3D>();
        foreach (var group in grouped)
        {
            var items = group.ToList();
            double weightKg = options.Aggregation == SurfaceAggregation.MaxWeight
                ? items.Max(s => s.WeightKg)
                : items.Average(s => s.WeightKg);

            // Pick the representative set (heaviest working set) for hover tooltip details
            var repSet = items
                .OrderByDescending(s => s.WeightKg)
                .ThenByDescending(s => s.Rpe ?? -1)
                .First();

            result.Add(new DataPoint3D(
                Date: group.Key.PerformedAt,
                DayOffset: group.Key.PerformedAt.DayNumber - minDate.DayNumber,
                Reps: group.Key.Reps,
                WeightKg: weightKg,
                WeightDisplay: WeightConverter.ToDisplay(weightKg, options.DisplayUnit),
                SetCount: items.Count,
                RepresentativeSet: repSet));
        }

        return result;
    }
}
