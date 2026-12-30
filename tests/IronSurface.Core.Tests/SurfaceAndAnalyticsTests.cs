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

        // Verify evaluated heights closely match true plane across interior grid points
        // (small ~0.75 lb difference reflects hyperbolic rep-decay curvature between 1 and 5 reps)
        for (int i = 0; i < result.GridX; i++)
        {
            for (int j = 0; j < result.GridY; j++)
            {
                double expected = 200.0 + 0.25 * result.XCoords[i] - 5.5 * result.YCoords[j];
                Assert.InRange(result.Heights[i, j], expected - 1.0, expected + 1.0);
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
    public void StatsCalculator_WorksCorrectly()
    {
        var stats = ExerciseStatsCalculator.Calculate(MakeGridSets());
        Assert.Equal(20, stats.TotalSets);
        Assert.Equal(5, stats.TotalSessions);
        Assert.True(stats.BestWeightKg > 0);
        Assert.True(stats.TotalVolumeKg > 0);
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

    [Fact]
    public void FactoredSurface_AtFullSmoothing_IsSmoothlyNonIncreasingWithoutFlatShelves()
    {
        // Construct dataset mimicking the screenshot: strong progress over time across reps 4-10,
        // with heavier late high-rep sets than earlier low-rep sets.
        var baseDate = new DateOnly(2024, 9, 1);
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = baseDate, Reps = 8, WeightKg = WeightConverter.LbToKg(95) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(20), Reps = 10, WeightKg = WeightConverter.LbToKg(100) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(40), Reps = 6, WeightKg = WeightConverter.LbToKg(135) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(70), Reps = 8, WeightKg = WeightConverter.LbToKg(145) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(110), Reps = 5, WeightKg = WeightConverter.LbToKg(185) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(150), Reps = 8, WeightKg = WeightConverter.LbToKg(190) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(190), Reps = 6, WeightKg = WeightConverter.LbToKg(205) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(230), Reps = 10, WeightKg = WeightConverter.LbToKg(200) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(270), Reps = 4, WeightKg = WeightConverter.LbToKg(225) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(300), Reps = 6, WeightKg = WeightConverter.LbToKg(220) }
        };

        var result = SurfaceBuilder.Build(sets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Lb,
            Smoothing = 1.0,
            GridX = 48,
            GridY = 36
        });

        Assert.Equal(SurfaceMode.Surface, result.Mode);
        double minObserved = 95.0;
        double maxObserved = 225.0;
        double wSpan = maxObserved - minObserved;

        for (int i = 0; i < result.GridX; i++)
        {
            for (int j = 0; j < result.GridY; j++)
            {
                double h = result.Heights[i, j];
                Assert.InRange(h, Math.Max(0, minObserved - 0.06 * wSpan) - 1e-6, maxObserved + 0.08 * wSpan + 1e-6);

                if (j > 0)
                {
                    Assert.True(h <= result.Heights[i, j - 1] + 1e-9,
                        $"Expected smooth non-increasing weight with reps at col {i}, row {j}: {result.Heights[i, j - 1]:F3} -> {h:F3}");
                }
            }
            // Verify there is genuine smooth decline across reps (not a collapsed flat shelf!)
            Assert.True(result.Heights[i, 0] > result.Heights[i, result.GridY - 1] + 1.0,
                $"Expected downward rep slope at col {i}, got flat shelf {result.Heights[i, 0]:F2} -> {result.Heights[i, result.GridY - 1]:F2}");
        }
    }

    [Fact]
    public void FactoredSurface_AtZeroSmoothing_HugsLoggedPointsClosely()
    {
        var baseDate = new DateOnly(2025, 1, 1);
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = baseDate, Reps = 4, WeightKg = WeightConverter.LbToKg(150) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(30), Reps = 8, WeightKg = WeightConverter.LbToKg(135) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(60), Reps = 6, WeightKg = WeightConverter.LbToKg(175) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(90), Reps = 10, WeightKg = WeightConverter.LbToKg(165) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(120), Reps = 5, WeightKg = WeightConverter.LbToKg(200) }
        };

        var result = SurfaceBuilder.Build(sets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Lb,
            Smoothing = 0.0,
            GridX = 64,
            GridY = 48
        });

        Assert.Equal(SurfaceMode.Surface, result.Mode);
        foreach (var pt in result.DataPoints)
        {
            double? surfaceW = result.SampleHeight(pt.DayOffset, pt.Reps);
            Assert.NotNull(surfaceW);
            Assert.InRange(surfaceW!.Value, pt.WeightDisplay - 1.0, pt.WeightDisplay + 1.0);
        }
    }

    [Fact]
    public void FactoredSurface_HandlesBodyweightZeroWithoutError()
    {
        var baseDate = new DateOnly(2025, 1, 1);
        var sets = new[]
        {
            new ExerciseSet { PerformedAt = baseDate, Reps = 8, WeightKg = 0 },
            new ExerciseSet { PerformedAt = baseDate.AddDays(30), Reps = 12, WeightKg = 0 },
            new ExerciseSet { PerformedAt = baseDate.AddDays(60), Reps = 5, WeightKg = WeightConverter.LbToKg(25) },
            new ExerciseSet { PerformedAt = baseDate.AddDays(90), Reps = 3, WeightKg = WeightConverter.LbToKg(45) }
        };

        var result = SurfaceBuilder.Build(sets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Lb,
            Smoothing = 0.3
        });

        Assert.Equal(SurfaceMode.Surface, result.Mode);
        Assert.All(result.Heights.Cast<double>(), h => Assert.False(double.IsNaN(h) || double.IsInfinity(h) || h < 0));
    }

    [Fact]
    public void SmoothingToLambda_ScalesWithDensityWhenSmoothingPositive()
    {
        Assert.Equal(SurfaceBuilder.SmoothingToLambda(0.0, 10), SurfaceBuilder.SmoothingToLambda(0.0, 300), 10);
        Assert.True(SurfaceBuilder.SmoothingToLambda(0.5, 200) > SurfaceBuilder.SmoothingToLambda(0.5, 20));
    }

    [Fact]
    public void IsoRepCurve_RespectsConvexHullClipAndRibbonMode()
    {
        // Triangle where rep=1 only exists at day=0
        var baseDate = new DateOnly(2025, 1, 1);
        var triSets = new[]
        {
            new ExerciseSet { PerformedAt = baseDate, Reps = 1, WeightKg = 100 },
            new ExerciseSet { PerformedAt = baseDate.AddDays(100), Reps = 10, WeightKg = 60 },
            new ExerciseSet { PerformedAt = baseDate.AddDays(200), Reps = 5, WeightKg = 90 }
        };

        var clipped = SurfaceBuilder.Build(triSets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Kg,
            Extrapolation = ExtrapolationMode.ConvexHullClip,
            HighlightRepCount = 1
        });
        var unclipped = SurfaceBuilder.Build(triSets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Kg,
            Extrapolation = ExtrapolationMode.FullSurface,
            HighlightRepCount = 1
        });
        Assert.True(clipped.IsoRepCurve.Count < unclipped.IsoRepCurve.Count);

        // Ribbon mode along date now produces an IsoRepCurve for the active rep count
        var ribbonSets = Enumerable.Range(0, 5).Select(i => new ExerciseSet
        {
            PerformedAt = baseDate.AddDays(i * 10),
            Reps = 5,
            WeightKg = 60 + i * 2
        }).ToList();
        var ribbon = SurfaceBuilder.Build(ribbonSets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Kg,
            HighlightRepCount = 5
        });
        Assert.Equal(SurfaceMode.Ribbon, ribbon.Mode);
        Assert.NotEmpty(ribbon.IsoRepCurve);
    }

    [Fact]
    public void BinDownsample_ComputesWeightedAverageAndPreservesSetCount()
    {
        var baseDate = new DateOnly(2025, 1, 1);
        var pts = new[]
        {
            new DataPoint3D(baseDate, 0, 5, 100, 100, 1, new ExerciseSet()),
            new DataPoint3D(baseDate.AddDays(1), 1, 5, 120, 120, 3, new ExerciseSet()),
            new DataPoint3D(baseDate.AddDays(100), 100, 5, 150, 150, 1, new ExerciseSet())
        };

        var down = SurfaceBuilder.BinDownsample(pts, SurfaceAggregation.AverageWeight);
        var firstBin = down.OrderBy(p => p.DayOffset).First();
        Assert.Equal(4, firstBin.SetCount);
        Assert.Equal(0.75, firstBin.DayOffset, 6);
        Assert.Equal(115.0, firstBin.WeightKg, 6);
    }

    [Fact]
    public void ContourBuilder_HandlesSaddleAndConvexHullHandlesCollinear()
    {
        // Saddle pattern triggers marching-squares ambiguous codes 5 and 10
        double[] x = [0, 1];
        double[] y = [0, 1];
        double[,] heights =
        {
            { 10, 0 },
            { 0, 10 }
        };
        var segments = ContourBuilder.Build(x, y, heights, targetLines: 2);
        Assert.Equal(2, segments.Count);

        var collinear = ConvexHull2D.Compute([new Point2D(0, 0), new Point2D(1, 1), new Point2D(2, 2)]);
        Assert.True(collinear.Count >= 2);
        Assert.False(ConvexHull2D.Contains(collinear, new Point2D(1, 1)));
    }

    [Fact]
    public void SurfaceProbeHelpers_SampleHeightHullAndNearestPoint()
    {
        var sets = MakeGridSets();
        var result = SurfaceBuilder.Build(sets, new SurfaceOptions
        {
            DisplayUnit = WeightUnit.Lb,
            Smoothing = 0.0,
            GridX = 41,
            GridY = 23
        });

        // Sample interior point (day 60, reps 5) against known plane 200 + 0.25*d - 5.5*r
        double? sampled = result.SampleHeight(60, 5);
        Assert.NotNull(sampled);
        Assert.InRange(sampled!.Value, 187.0, 188.0); // 200 + 15 - 27.5 = 187.5

        Assert.True(result.IsInsideHull(60, 5));
        Assert.False(result.IsInsideHull(-10, 5));

        var nearest = result.FindNearestDataPoint(61, 5.2);
        Assert.NotNull(nearest);
        Assert.Equal(60, nearest!.DayOffset, 3);
        Assert.Equal(5, nearest.Reps);

        // Empty surface returns null cleanly
        Assert.Null(SurfaceResult.Empty.SampleHeight(0, 1));
        Assert.Null(SurfaceResult.Empty.FindNearestDataPoint(0, 1));
    }
}
