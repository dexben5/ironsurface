using IronSurface.Core.Models;

namespace IronSurface.Core.Surface;

public static class SurfaceBuilder
{
    public const double ConfidenceSigma = 0.16;
    private const int MaxSolverPoints = 320;

    public static SurfaceResult Build(IEnumerable<ExerciseSet> rawSets, SurfaceOptions options)
    {
        var points = SetAggregator.Aggregate(rawSets, options);
        if (points.Count == 0)
            return SurfaceResult.Empty;

        var minDate = points.Min(p => p.Date);
        var maxDate = points.Max(p => p.Date);
        double minDay = points.Min(p => p.DayOffset);
        double maxDay = points.Max(p => p.DayOffset);
        double minReps = points.Min(p => p.Reps);
        double maxReps = points.Max(p => p.Reps);
        double rawMinW = points.Min(p => p.WeightDisplay);
        double rawMaxW = points.Max(p => p.WeightDisplay);

        // Single point or two points
        if (points.Count == 1)
        {
            return new SurfaceResult
            {
                Mode = SurfaceMode.PointsOnly,
                DataPoints = points,
                MinDate = minDate,
                MaxDate = maxDate,
                MinDay = minDay,
                MaxDay = maxDay,
                MinReps = minReps,
                MaxReps = maxReps,
                MinWeight = Math.Max(0, rawMinW * 0.8),
                MaxWeight = rawMaxW * 1.15 + 5
            };
        }

        if (points.Count == 2)
        {
            return new SurfaceResult
            {
                Mode = SurfaceMode.Line,
                DataPoints = points,
                MinDate = minDate,
                MaxDate = maxDate,
                MinDay = minDay,
                MaxDay = maxDay,
                MinReps = minReps,
                MaxReps = maxReps,
                MinWeight = Math.Max(0, rawMinW - 10),
                MaxWeight = rawMaxW + 10
            };
        }

        double daySpan = maxDay - minDay;
        double repSpan = maxReps - minReps;
        double wSpan = Math.Max(1.0, rawMaxW - rawMinW);

        // Check collinearity along Date or Reps axis -> smooth 3D Ribbon fallback
        bool flatReps = repSpan < 1e-6;
        bool flatDates = daySpan < 1e-6;

        if (flatReps || flatDates)
        {
            double ribbonLambda = SmoothingToLambda(options.Smoothing, points.Count);
            return BuildRibbon(points, minDate, maxDate, minDay, maxDay, minReps, maxReps, rawMinW, rawMaxW, flatReps, ribbonLambda, options);
        }

        // Subsample gently if an exercise has an enormous history so TPS stays instantaneous
        var solverPoints = points.Count > MaxSolverPoints
            ? BinDownsample(points, options.Aggregation)
            : points;

        double lambda = SmoothingToLambda(options.Smoothing, solverPoints.Count);

        var normPts = solverPoints.Select(p => (
            X: (p.DayOffset - minDay) / daySpan,
            Y: (p.Reps - minReps) / repSpan,
            Z: p.WeightDisplay
        )).ToList();

        var interpolator = TpsRbfInterpolator.Fit(normPts, lambda);
        if (interpolator == null)
        {
            // Numerically collinear points (e.g., strictly diagonal line in date-rep space)
            bool varyDate = daySpan >= repSpan;
            return BuildRibbon(points, minDate, maxDate, minDay, maxDay, minReps, maxReps, rawMinW, rawMaxW, varyDate, lambda, options);
        }

        int gx = Math.Max(8, options.GridX);
        int gy = Math.Max(8, options.GridY);
        var xCoords = new double[gx];
        var yCoords = new double[gy];
        for (int i = 0; i < gx; i++) xCoords[i] = minDay + daySpan * i / (gx - 1);
        for (int j = 0; j < gy; j++) yCoords[j] = minReps + repSpan * j / (gy - 1);

        var normPts2D = points
            .Select(p => new Point2D((p.DayOffset - minDay) / daySpan, (p.Reps - minReps) / repSpan))
            .ToList();
        var hull = ConvexHull2D.Compute(normPts2D);

        var heights = new double[gx, gy];
        var confidence = new double[gx, gy];
        var inHull = new bool[gx, gy];

        // Strictly bound fitted surface to the real observed weight range so TPS never invents
        // phantom PR peaks or dives disconnected from logged sets.
        double clampLo = Math.Max(0, rawMinW);
        double clampHi = Math.Max(clampLo, rawMaxW);

        var colBuffer = new double[gy];
        for (int i = 0; i < gx; i++)
        {
            double nx = (double)i / (gx - 1);
            for (int j = 0; j < gy; j++)
            {
                double ny = (double)j / (gy - 1);
                colBuffer[j] = Math.Clamp(interpolator.Evaluate(nx, ny), clampLo, clampHi);
            }

            // Enforce biomechanically consistent non-increasing weight as reps increase on any given date
            // using Pool Adjacent Violators (PAVA). Already-monotone curves are left completely unchanged.
            ApplyNonIncreasingPava(colBuffer);

            for (int j = 0; j < gy; j++)
            {
                heights[i, j] = colBuffer[j];
            }
        }

        double surfMin = rawMinW;
        double surfMax = rawMaxW;

        for (int i = 0; i < gx; i++)
        {
            double nx = (double)i / (gx - 1);
            for (int j = 0; j < gy; j++)
            {
                double ny = (double)j / (gy - 1);
                double z = heights[i, j];

                bool inside = ConvexHull2D.Contains(hull, new Point2D(nx, ny), tolerance: 0.015);
                inHull[i, j] = inside;

                // C1-smooth falloff from exact distance outside the convex hull (zero cliff/stair-stepping)
                double outDist = ConvexHull2D.DistanceOutside(hull, new Point2D(nx, ny));
                double conf = Math.Exp(-(outDist * outDist) / (2.0 * ConfidenceSigma * ConfidenceSigma));
                confidence[i, j] = Math.Clamp(conf, 0.0, 1.0);

                if (options.Extrapolation != ExtrapolationMode.ConvexHullClip || inside)
                {
                    if (z < surfMin) surfMin = z;
                    if (z > surfMax) surfMax = z;
                }
            }
        }

        // Contour mask respects hull clipping when selected
        bool[,]? contourMask = options.Extrapolation == ExtrapolationMode.ConvexHullClip ? inHull : null;
        var contours = ContourBuilder.Build(xCoords, yCoords, heights, contourMask);

        // Optional iso-rep slice curve sampled directly from the finalized (clamped + monotone) height grid
        // so it always hugs the rendered surface and respects ConvexHullClip.
        var isoRepCurve = new List<SurfacePoint3D>();
        if (options.HighlightRepCount.HasValue)
        {
            int targetRep = options.HighlightRepCount.Value;
            if (targetRep >= minReps && targetRep <= maxReps)
            {
                double ny = (targetRep - minReps) / repSpan;
                bool clipHull = options.Extrapolation == ExtrapolationMode.ConvexHullClip;
                const int samples = 64;
                for (int i = 0; i < samples; i++)
                {
                    double nx = (double)i / (samples - 1);
                    if (clipHull && !ConvexHull2D.Contains(hull, new Point2D(nx, ny), tolerance: 0.015))
                        continue;

                    double day = minDay + nx * daySpan;
                    double z = SampleGridBilinear(heights, nx, ny);
                    isoRepCurve.Add(new SurfacePoint3D(day, targetRep, z));
                }
            }
        }

        return new SurfaceResult
        {
            Mode = SurfaceMode.Surface,
            DataPoints = points,
            MinDate = minDate,
            MaxDate = maxDate,
            MinDay = minDay,
            MaxDay = maxDay,
            MinReps = minReps,
            MaxReps = maxReps,
            MinWeight = Math.Max(0, surfMin),
            MaxWeight = Math.Max(surfMin + 1, surfMax),
            GridX = gx,
            GridY = gy,
            XCoords = xCoords,
            YCoords = yCoords,
            Heights = heights,
            Confidence = confidence,
            InHull = inHull,
            NormalizedHull = hull,
            Contours = contours,
            IsoRepCurve = isoRepCurve
        };
    }

    private static SurfaceResult BuildRibbon(
        IReadOnlyList<DataPoint3D> points,
        DateOnly minDate, DateOnly maxDate,
        double minDay, double maxDay,
        double minReps, double maxReps,
        double rawMinW, double rawMaxW,
        bool varyAlongDate,
        double lambda,
        SurfaceOptions options)
    {
        int gx = varyAlongDate ? Math.Max(16, options.GridX) : 6;
        int gy = varyAlongDate ? 6 : Math.Max(16, options.GridY);

        double tMin = varyAlongDate ? minDay : minReps;
        double tMax = varyAlongDate ? maxDay : maxReps;
        double tSpan = Math.Max(1.0, tMax - tMin);

        double activeMin = varyAlongDate ? minReps - 0.5 : minDay - 1.0;
        double activeMax = varyAlongDate ? maxReps + 0.5 : maxDay + 1.0;

        var pts1D = points
            .Select(p => (T: ((varyAlongDate ? p.DayOffset : p.Reps) - tMin) / tSpan, Z: p.WeightDisplay))
            .GroupBy(p => Math.Round(p.T, 6))
            .Select(g => (T: g.Key, Z: options.Aggregation == SurfaceAggregation.MaxWeight ? g.Max(x => x.Z) : g.Average(x => x.Z)))
            .OrderBy(p => p.T)
            .ToList();

        var curve = TpsRbfInterpolator.Fit1D(pts1D, lambda) ?? (_ => pts1D.Average(p => p.Z));

        var xCoords = new double[gx];
        var yCoords = new double[gy];
        var heights = new double[gx, gy];
        var confidence = new double[gx, gy];
        var inHull = new bool[gx, gy];

        double clampLo = Math.Max(0, rawMinW);
        double clampHi = Math.Max(clampLo, rawMaxW);

        if (varyAlongDate)
        {
            for (int i = 0; i < gx; i++) xCoords[i] = tMin + tSpan * i / (gx - 1);
            for (int j = 0; j < gy; j++) yCoords[j] = activeMin + (activeMax - activeMin) * j / (gy - 1);
        }
        else
        {
            for (int i = 0; i < gx; i++) xCoords[i] = activeMin + (activeMax - activeMin) * i / (gx - 1);
            for (int j = 0; j < gy; j++) yCoords[j] = tMin + tSpan * j / (gy - 1);
        }

        double surfMin = rawMinW;
        double surfMax = rawMaxW;

        var repProfile = !varyAlongDate ? new double[gy] : null;
        if (repProfile != null)
        {
            for (int j = 0; j < gy; j++)
            {
                double nt = (double)j / (gy - 1);
                repProfile[j] = Math.Clamp(curve(nt), clampLo, clampHi);
            }
            ApplyNonIncreasingPava(repProfile);
        }

        for (int i = 0; i < gx; i++)
        {
            for (int j = 0; j < gy; j++)
            {
                double z = repProfile != null
                    ? repProfile[j]
                    : Math.Clamp(curve((double)i / (gx - 1)), clampLo, clampHi);
                heights[i, j] = z;
                confidence[i, j] = 0.92;
                inHull[i, j] = true;
                if (z < surfMin) surfMin = z;
                if (z > surfMax) surfMax = z;
            }
        }

        var isoRepCurve = new List<SurfacePoint3D>();
        if (options.HighlightRepCount.HasValue)
        {
            int targetRep = options.HighlightRepCount.Value;
            if (varyAlongDate && Math.Abs(targetRep - minReps) < 0.51)
            {
                for (int i = 0; i < gx; i++)
                    isoRepCurve.Add(new SurfacePoint3D(xCoords[i], targetRep, heights[i, 0]));
            }
            else if (!varyAlongDate && targetRep >= minReps && targetRep <= maxReps)
            {
                double ny = (targetRep - minReps) / Math.Max(1e-6, maxReps - minReps);
                double z = SampleGridBilinear(heights, 0.5, ny);
                for (int i = 0; i < gx; i++)
                    isoRepCurve.Add(new SurfacePoint3D(xCoords[i], targetRep, z));
            }
        }

        return new SurfaceResult
        {
            Mode = SurfaceMode.Ribbon,
            DataPoints = points,
            MinDate = minDate,
            MaxDate = maxDate,
            MinDay = varyAlongDate ? minDay : activeMin,
            MaxDay = varyAlongDate ? maxDay : activeMax,
            MinReps = varyAlongDate ? activeMin : minReps,
            MaxReps = varyAlongDate ? activeMax : maxReps,
            MinWeight = Math.Max(0, surfMin),
            MaxWeight = Math.Max(surfMin + 1, surfMax),
            GridX = gx,
            GridY = gy,
            XCoords = xCoords,
            YCoords = yCoords,
            Heights = heights,
            Confidence = confidence,
            InHull = inHull,
            IsoRepCurve = isoRepCurve
        };
    }

    /// <summary>
    /// Maps normalized smoothing [0..1] to TPS diagonal regularization lambda.
    /// Scales smoothly with point count so the slider behaves consistently on both
    /// small (10 pts) and large (250+ pts) exercise histories while remaining exact at 0.
    /// </summary>
    public static double SmoothingToLambda(double smoothing, int pointCount = 20)
    {
        double s = Math.Clamp(smoothing, 0.0, 1.0);
        double baseLambda = Math.Pow(10.0, -5.0 + s * 3.9); // 1e-5 (tight) to ~0.079 (smooth)
        if (s <= 1e-6) return baseLambda;

        double densityScale = Math.Max(0.4, pointCount / 20.0);
        double blend = Math.Pow(densityScale, s); // 1.0 near tight fit, full scaling when smoothing > 0
        return baseLambda * blend;
    }

    /// <summary>
    /// Projects <paramref name="values"/> onto the closest non-increasing sequence (L2 norm)
    /// using the Pool Adjacent Violators Algorithm (PAVA). O(n) time; exact no-op when already non-increasing.
    /// </summary>
    internal static void ApplyNonIncreasingPava(double[] values)
    {
        int n = values.Length;
        if (n <= 1) return;

        // Maintain stack of pooled blocks: (sum, count, startIndex)
        var blockSum = new double[n];
        var blockCount = new int[n];
        int top = -1;

        for (int i = 0; i < n; i++)
        {
            top++;
            blockSum[top] = values[i];
            blockCount[top] = 1;

            // Merge while previous block's average is strictly less than current block's average
            while (top > 0 && (blockSum[top - 1] / blockCount[top - 1]) < (blockSum[top] / blockCount[top]))
            {
                blockSum[top - 1] += blockSum[top];
                blockCount[top - 1] += blockCount[top];
                top--;
            }
        }

        int writeIdx = 0;
        for (int b = 0; b <= top; b++)
        {
            double avg = blockSum[b] / blockCount[b];
            for (int k = 0; k < blockCount[b]; k++)
                values[writeIdx++] = avg;
        }
    }

    private static double SampleGridBilinear(double[,] grid, double nx, double ny)
    {
        int gx = grid.GetLength(0);
        int gy = grid.GetLength(1);
        double fx = Math.Clamp(nx, 0.0, 1.0) * (gx - 1);
        double fy = Math.Clamp(ny, 0.0, 1.0) * (gy - 1);
        int x0 = Math.Min(gx - 2, (int)Math.Floor(fx));
        int y0 = Math.Min(gy - 2, (int)Math.Floor(fy));
        double tx = fx - x0;
        double ty = fy - y0;

        double a = grid[x0, y0] + (grid[x0 + 1, y0] - grid[x0, y0]) * tx;
        double b = grid[x0, y0 + 1] + (grid[x0 + 1, y0 + 1] - grid[x0, y0 + 1]) * tx;
        return a + (b - a) * ty;
    }

    internal static IReadOnlyList<DataPoint3D> BinDownsample(
        IReadOnlyList<DataPoint3D> points,
        SurfaceAggregation aggregation)
    {
        double minDay = points.Min(p => p.DayOffset);
        double maxDay = points.Max(p => p.DayOffset);
        double span = Math.Max(1.0, maxDay - minDay);
        var originDate = points[0].Date.AddDays(-(int)Math.Round(points[0].DayOffset));
        const int bins = 24;

        return points
            .GroupBy(p => (Bin: (int)Math.Min(bins - 1, Math.Floor((p.DayOffset - minDay) / span * bins)), p.Reps))
            .Select(g =>
            {
                var items = g.ToList();
                int totalSets = items.Sum(x => Math.Max(1, x.SetCount));

                if (aggregation == SurfaceAggregation.MaxWeight)
                {
                    var maxPt = items.OrderByDescending(x => x.WeightKg).First();
                    return maxPt with { SetCount = totalSets };
                }

                // True set-count-weighted centroid in (DayOffset, Weight)
                double avgDay = items.Sum(x => x.DayOffset * Math.Max(1, x.SetCount)) / totalSets;
                double avgKg = items.Sum(x => x.WeightKg * Math.Max(1, x.SetCount)) / totalSets;
                double avgDisplay = items.Sum(x => x.WeightDisplay * Math.Max(1, x.SetCount)) / totalSets;
                var repPt = items.OrderByDescending(x => x.WeightKg).First();

                return new DataPoint3D(
                    Date: originDate.AddDays((int)Math.Round(avgDay)),
                    DayOffset: avgDay,
                    Reps: g.Key.Reps,
                    WeightKg: avgKg,
                    WeightDisplay: avgDisplay,
                    SetCount: totalSets,
                    RepresentativeSet: repPt.RepresentativeSet);
            })
            .ToList();
    }
}
