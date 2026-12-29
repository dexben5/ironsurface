using IronSurface.Core.Models;

namespace IronSurface.Core.Surface;

public static class SurfaceBuilder
{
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
        double lambda = SmoothingToLambda(options.Smoothing);

        // Check collinearity along Date or Reps axis -> smooth 3D Ribbon fallback
        bool flatReps = repSpan < 1e-6;
        bool flatDates = daySpan < 1e-6;

        if (flatReps || flatDates)
        {
            return BuildRibbon(points, minDate, maxDate, minDay, maxDay, minReps, maxReps, rawMinW, rawMaxW, flatReps, lambda, options);
        }

        // Subsample gently if an exercise has an enormous history so TPS stays instantaneous
        var solverPoints = points.Count > MaxSolverPoints
            ? BinDownsample(points, options.Aggregation)
            : points;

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

        double clampLo = Math.Max(0, rawMinW - 0.30 * wSpan);
        double clampHi = rawMaxW + 0.30 * wSpan;

        double surfMin = rawMinW;
        double surfMax = rawMaxW;

        for (int i = 0; i < gx; i++)
        {
            double nx = (double)i / (gx - 1);
            for (int j = 0; j < gy; j++)
            {
                double ny = (double)j / (gy - 1);
                double z = Math.Clamp(interpolator.Evaluate(nx, ny), clampLo, clampHi);
                heights[i, j] = z;

                bool inside = ConvexHull2D.Contains(hull, new Point2D(nx, ny), tolerance: 0.015);
                inHull[i, j] = inside;

                // C1-smooth falloff from exact distance outside the convex hull (zero cliff/stair-stepping)
                double outDist = ConvexHull2D.DistanceOutside(hull, new Point2D(nx, ny));
                const double sigma = 0.16;
                double conf = Math.Exp(-(outDist * outDist) / (2.0 * sigma * sigma));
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

        // Optional iso-rep slice curve across the active date range
        var isoRepCurve = new List<SurfacePoint3D>();
        if (options.HighlightRepCount.HasValue)
        {
            int targetRep = options.HighlightRepCount.Value;
            if (targetRep >= minReps && targetRep <= maxReps)
            {
                double ny = (targetRep - minReps) / repSpan;
                const int samples = 64;
                for (int i = 0; i < samples; i++)
                {
                    double nx = (double)i / (samples - 1);
                    double day = minDay + nx * daySpan;
                    double z = Math.Clamp(interpolator.Evaluate(nx, ny), clampLo, clampHi);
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

        double wSpan = Math.Max(1.0, rawMaxW - rawMinW);
        double clampLo = Math.Max(0, rawMinW - 0.25 * wSpan);
        double clampHi = rawMaxW + 0.25 * wSpan;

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

        for (int i = 0; i < gx; i++)
        {
            for (int j = 0; j < gy; j++)
            {
                double nt = varyAlongDate ? (double)i / (gx - 1) : (double)j / (gy - 1);
                double z = Math.Clamp(curve(nt), clampLo, clampHi);
                heights[i, j] = z;
                confidence[i, j] = 0.92;
                inHull[i, j] = true;
                if (z < surfMin) surfMin = z;
                if (z > surfMax) surfMax = z;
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
            InHull = inHull
        };
    }

    public static double SmoothingToLambda(double smoothing)
    {
        double s = Math.Clamp(smoothing, 0.0, 1.0);
        return Math.Pow(10.0, -5.0 + s * 3.9); // 1e-5 (tight) to ~0.079 (smooth)
    }

    private static IReadOnlyList<DataPoint3D> BinDownsample(
        IReadOnlyList<DataPoint3D> points,
        SurfaceAggregation aggregation)
    {
        double minDay = points.Min(p => p.DayOffset);
        double maxDay = points.Max(p => p.DayOffset);
        double span = Math.Max(1.0, maxDay - minDay);
        const int bins = 24;

        return points
            .GroupBy(p => (Bin: (int)Math.Min(bins - 1, Math.Floor((p.DayOffset - minDay) / span * bins)), p.Reps))
            .Select(g =>
            {
                var best = aggregation == SurfaceAggregation.MaxWeight
                    ? g.OrderByDescending(x => x.WeightKg).First()
                    : g.OrderBy(x => Math.Abs(x.WeightKg - g.Average(y => y.WeightKg))).First();
                return best;
            })
            .ToList();
    }
}
