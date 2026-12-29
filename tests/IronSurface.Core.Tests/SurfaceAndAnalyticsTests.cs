using IronSurface.Core.Analytics;
using IronSurface.Core.Models;
using IronSurface.Core.Surface;

namespace IronSurface.Core.Tests;

public class SurfaceAndAnalyticsTests
{
    private static List<ExerciseSet> MakeGridSets()
    {
        var baseDate = new DateOnly(2026, 1, 1);
        var sets = new List<ExerciseSet>();
        int[] repValues = [1, 5, 8, 12];
        int[] dayOffsets = [0, 30, 60, 90, 120];

        foreach (var d in dayOffsets)
        {
            foreach (var r in repValues)
            {
                // Realistic linear surface: weight rises over time, drops with reps
                double weightLb = 200.0 + 0.25 * d - 5.5 * r;
                sets.Add(new ExerciseSet
                {
                    PerformedAt = baseDate.AddDays(d),
                    Reps = r,
                    WeightKg = WeightConverter.LbToKg(weightLb)
                });
            }
        }
        return sets;
    }

    [Fact]
    public void EmptySets_ReturnsEmptySurface()
    {
        var result = SurfaceBuilder.Build([], new SurfaceOptions());
        Assert.Equal(SurfaceMode.Empty, result.Mode);
        Assert.Empty(result.DataPoints);
    }

    [Fact]
    public void SinglePoint_ReturnsPointsOnly()
    {
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = new DateOnly(2026, 5, 1), Reps = 5, WeightKg = 80 }
        };
        var result = SurfaceBuilder.Build(sets, new SurfaceOptions { DisplayUnit = WeightUnit.Kg });
        Assert.Equal(SurfaceMode.PointsOnly, result.Mode);
        Assert.Single(result.DataPoints);
        Assert.Equal(80, result.DataPoints[0].WeightDisplay, 3);
    }

    [Fact]
    public void TwoPoints_ReturnsLineMode()
    {
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = new DateOnly(2026, 5, 1), Reps = 5, WeightKg = 80 },
            new ExerciseSet { PerformedAt = new DateOnly(2026, 5, 15), Reps = 5, WeightKg = 85 }
        };
        var result = SurfaceBuilder.Build(sets, new SurfaceOptions { DisplayUnit = WeightUnit.Kg });
        Assert.Equal(SurfaceMode.Line, result.Mode);
        Assert.Equal(2, result.DataPoints.Count);
    }

    [Fact]
    public void CollinearReps_FallsBackToRibbonWithoutError()
    {
        var baseDate = new DateOnly(2026, 1, 1);
        var sets = Enumerable.Range(0, 6).Select(i => new ExerciseSet
        {
            PerformedAt = baseDate.AddDays(i * 14),
            Reps = 5,
            WeightKg = 60 + i * 2.5
        }).ToList();

        var result = SurfaceBuilder.Build(sets, new SurfaceOptions { DisplayUnit = WeightUnit.Kg });
        Assert.Equal(SurfaceMode.Ribbon, result.Mode);
        Assert.True(result.GridX >= 16);
        Assert.All(result.Heights.Cast<double>(), h => Assert.False(double.IsNaN(h) || double.IsInfinity(h)));
    }

    [Fact]
    public void PlanarData_TpsReproducesExactValues()
    {
        var sets = MakeGridSets();
        var options = new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Lb,
            Smoothing = 0.0,
            GridX = 41,
            GridY = 23
        };

        var result = SurfaceBuilder.Build(sets, options);
        Assert.Equal(SurfaceMode.Surface, result.Mode);

        // Verify evaluated heights closely match true plane at interior grid points
        for (int i = 0; i < result.GridX; i++)
        {
            for (int j = 0; j < result.GridY; j++)
            {
                double expected = 200.0 + 0.25 * result.XCoords[i] - 5.5 * result.YCoords[j];
                Assert.InRange(result.Heights[i, j], expected - 0.5, expected + 0.5);
            }
        }
    }

    [Fact]
    public void DuplicateDateAndReps_AggregatesMaxOrAverage()
    {
        var day = new DateOnly(2026, 3, 1);
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = day, Reps = 5, WeightKg = 60 },
            new ExerciseSet { PerformedAt = day, Reps = 5, WeightKg = 80 },
            new ExerciseSet { PerformedAt = day, Reps = 5, WeightKg = 100 }
        };

        var maxRes = SetAggregator.Aggregate(sets, new SurfaceOptions
        {
            Aggregation = SurfaceAggregation.MaxWeight,
            DisplayUnit = WeightUnit.Kg
        });
        var avgRes = SetAggregator.Aggregate(sets, new SurfaceOptions
        {
            Aggregation = SurfaceAggregation.AverageWeight,
            DisplayUnit = WeightUnit.Kg
        });

        Assert.Single(maxRes);
        Assert.Equal(100, maxRes[0].WeightDisplay, 3);
        Assert.Equal(3, maxRes[0].SetCount);

        Assert.Single(avgRes);
        Assert.Equal(80, avgRes[0].WeightDisplay, 3);
    }

    [Fact]
    public void WarmupsExcludedByDefault()
    {
        var day = new DateOnly(2026, 3, 1);
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = day, Reps = 5, WeightKg = 40, IsWarmup = true },
            new ExerciseSet { PerformedAt = day, Reps = 5, WeightKg = 100, IsWarmup = false }
        };

        var excluded = SetAggregator.Aggregate(sets, new SurfaceOptions { IncludeWarmups = false, DisplayUnit = WeightUnit.Kg });
        var included = SetAggregator.Aggregate(sets, new SurfaceOptions { IncludeWarmups = true, DisplayUnit = WeightUnit.Kg, Aggregation = SurfaceAggregation.AverageWeight });

        Assert.Equal(100, excluded[0].WeightDisplay, 3);
        Assert.Equal(70, included[0].WeightDisplay, 3);
    }

    [Fact]
    public void ContoursAndIsoRepSliceGenerated()
    {
        var sets = MakeGridSets();
        var result = SurfaceBuilder.Build(sets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Lb,
            Smoothing = 0.2,
            HighlightRepCount = 5
        });

        Assert.NotEmpty(result.Contours);
        Assert.Equal(64, result.IsoRepCurve.Count);
        Assert.All(result.IsoRepCurve, p => Assert.Equal(5, p.Reps));
        // Over 120 days weight at 5 reps should rise
        Assert.True(result.IsoRepCurve[^1].Weight > result.IsoRepCurve[0].Weight);
    }

    [Fact]
    public void E1rmAndStatsCalculator_WorkCorrectly()
    {
        Assert.Equal(100, E1rmCalculator.Epley(100, 1), 3);
        Assert.Equal(100 * (1 + 5.0 / 30.0), E1rmCalculator.Epley(100, 5), 3);
        Assert.Equal(100, E1rmCalculator.Brzycki(100, 1), 3);

        var stats = ExerciseStatsCalculator.Calculate(MakeGridSets());
        Assert.Equal(20, stats.TotalWorkingSets);
        Assert.Equal(5, stats.TotalSessions);
        Assert.True(stats.BestE1rmKg > 0);
        Assert.True(stats.E1rmTrendKgPerMonth > 0);
        Assert.Equal(4, stats.RepRangePrs.Count);
    }

    [Fact]
    public void ConfidenceFade_IsSmoothAcrossConvexHullBoundary()
    {
        // 3-point triangle (exact case that previously caused a jagged discontinuity)
        var baseDate = new DateOnly(2025, 1, 1);
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = baseDate, Reps = 1, WeightKg = WeightConverter.LbToKg(50) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(120), Reps = 10, WeightKg = WeightConverter.LbToKg(100) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(240), Reps = 3, WeightKg = WeightConverter.LbToKg(90) }
        };

        var result = SurfaceBuilder.Build(sets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Lb,
            Extrapolation = ExtrapolationMode.ConfidenceFade,
            GridX = 64,
            GridY = 48
        });

        Assert.Equal(3, result.NormalizedHull.Count);

        // No adjacent grid vertices should have a sharp confidence cliff
        double maxJump = 0;
        for (int i = 0; i < result.GridX - 1; i++)
        {
            for (int j = 0; j < result.GridY - 1; j++)
            {
                double dx = Math.Abs(result.Confidence[i + 1, j] - result.Confidence[i, j]);
                double dy = Math.Abs(result.Confidence[i, j + 1] - result.Confidence[i, j]);
                maxJump = Math.Max(maxJump, Math.Max(dx, dy));
            }
        }
        Assert.True(maxJump < 0.12, $"Expected smooth confidence gradient, found max jump {maxJump:F3}");

        // Exact distance helper returns 0 inside hull and positive outside
        var centroid = new Point2D(
            result.NormalizedHull.Average(p => p.X),
            result.NormalizedHull.Average(p => p.Y));
        Assert.Equal(0.0, ConvexHull2D.DistanceOutside(result.NormalizedHull, centroid), 6);
        Assert.True(ConvexHull2D.DistanceOutside(result.NormalizedHull, new Point2D(1.5, 1.5)) > 0.5);
    }
}
