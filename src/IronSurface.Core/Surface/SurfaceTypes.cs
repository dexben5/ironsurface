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
}
