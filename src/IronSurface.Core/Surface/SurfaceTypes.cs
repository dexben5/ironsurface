using IronSurface.Core.Models;

namespace IronSurface.Core.Surface;

public sealed record DataPoint3D(
    DateOnly Date,
    double DayOffset,
    int Reps,
    double WeightKg,
    double WeightDisplay,
    int SetCount,
    ExerciseSet RepresentativeSet);

public sealed record ContourSegment3D(
    double WeightLevel,
    double X1, double Y1, double Z1,
    double X2, double Y2, double Z2);

public sealed record SurfacePoint3D(double DayOffset, double Reps, double Weight);

public sealed class SurfaceResult
{
    public SurfaceMode Mode { get; init; } = SurfaceMode.Empty;
    public IReadOnlyList<DataPoint3D> DataPoints { get; init; } = Array.Empty<DataPoint3D>();

    public DateOnly MinDate { get; init; }
    public DateOnly MaxDate { get; init; }
    public double MinDay { get; init; }
    public double MaxDay { get; init; }
    public double MinReps { get; init; }
    public double MaxReps { get; init; }
    public double MinWeight { get; init; }
    public double MaxWeight { get; init; }

    public int GridX { get; init; }
    public int GridY { get; init; }
    public double[] XCoords { get; init; } = Array.Empty<double>(); // DayOffset values
    public double[] YCoords { get; init; } = Array.Empty<double>(); // Rep values
    public double[,] Heights { get; init; } = new double[0, 0]; // Display weight units
    public double[,] Confidence { get; init; } = new double[0, 0]; // [0..1]
    public bool[,] InHull { get; init; } = new bool[0, 0];
    public IReadOnlyList<Point2D> NormalizedHull { get; init; } = Array.Empty<Point2D>();

    public IReadOnlyList<ContourSegment3D> Contours { get; init; } = Array.Empty<ContourSegment3D>();
    public IReadOnlyList<SurfacePoint3D> IsoRepCurve { get; init; } = Array.Empty<SurfacePoint3D>();

    public static SurfaceResult Empty { get; } = new() { Mode = SurfaceMode.Empty };

    /// <summary>
    /// Bilinearly samples the finalized (clamped + monotone) height grid at a continuous
    /// (dayOffset, reps) coordinate, returning null when the surface has no 2D height grid.
    /// </summary>
    public double? SampleHeight(double dayOffset, double reps)
    {
        if (GridX < 2 || GridY < 2 || XCoords.Length < 2 || YCoords.Length < 2)
            return null;

        double xMin = XCoords[0];
        double xMax = XCoords[^1];
        double yMin = YCoords[0];
        double yMax = YCoords[^1];
        double xSpan = xMax - xMin;
        double ySpan = yMax - yMin;

        double nx = xSpan > 1e-9 ? Math.Clamp((dayOffset - xMin) / xSpan, 0.0, 1.0) : 0.0;
        double ny = ySpan > 1e-9 ? Math.Clamp((reps - yMin) / ySpan, 0.0, 1.0) : 0.0;

        double fx = nx * (GridX - 1);
        double fy = ny * (GridY - 1);
        int x0 = Math.Min(GridX - 2, (int)Math.Floor(fx));
        int y0 = Math.Min(GridY - 2, (int)Math.Floor(fy));
        double tx = fx - x0;
        double ty = fy - y0;

        double a = Heights[x0, y0] + (Heights[x0 + 1, y0] - Heights[x0, y0]) * tx;
        double b = Heights[x0, y0 + 1] + (Heights[x0 + 1, y0 + 1] - Heights[x0, y0 + 1]) * tx;
        return a + (b - a) * ty;
    }

    /// <summary>
    /// Returns true if the given continuous (dayOffset, reps) point lies inside the data's convex hull.
    /// </summary>
    public bool IsInsideHull(double dayOffset, double reps, double tolerance = 0.015)
    {
        if (Mode == SurfaceMode.Ribbon) return true;
        if (NormalizedHull.Count < 3) return false;
        double dSpan = MaxDay - MinDay;
        double rSpan = MaxReps - MinReps;
        if (dSpan < 1e-9 || rSpan < 1e-9) return false;
        double nx = (dayOffset - MinDay) / dSpan;
        double ny = (reps - MinReps) / rSpan;
        return ConvexHull2D.Contains(NormalizedHull, new Point2D(nx, ny), tolerance);
    }

    /// <summary>
    /// Finds the nearest real logged data point in normalized (Date, Reps) space.
    /// </summary>
    public DataPoint3D? FindNearestDataPoint(double dayOffset, double reps)
    {
        if (DataPoints.Count == 0) return null;
        double dSpan = Math.Max(1.0, MaxDay - MinDay);
        double rSpan = Math.Max(1.0, MaxReps - MinReps);

        DataPoint3D? best = null;
        double bestDistSq = double.PositiveInfinity;
        foreach (var pt in DataPoints)
        {
            double dx = (pt.DayOffset - dayOffset) / dSpan;
            double dy = (pt.Reps - reps) / rSpan;
            double d2 = dx * dx + dy * dy;
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                best = pt;
            }
        }
        return best;
    }
}
