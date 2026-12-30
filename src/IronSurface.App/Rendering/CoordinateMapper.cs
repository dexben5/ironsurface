using System.Windows.Media.Media3D;
using IronSurface.Core.Surface;

namespace IronSurface.App.Rendering;

/// <summary>
/// Maps data coordinates (DayOffset, Reps, WeightDisplay) into a Z-up 3D world box:
/// X (left -> right): [0, SizeX]  = Date
/// Y (near -> far):   [0, SizeY]  = Reps
/// Z (bottom -> top): [0, SizeZ]  = Weight
/// </summary>
public sealed class CoordinateMapper
{
    public const double SizeX = 12.0;
    public const double SizeY = 9.0;
    public const double SizeZ = 6.5;

    public double MinDay { get; }
    public double MaxDay { get; }
    public double MinReps { get; }
    public double MaxReps { get; }
    public double MinWeight { get; }
    public double MaxWeight { get; }
    public DateOnly OriginDate { get; }

    public CoordinateMapper(SurfaceResult result)
    {
        OriginDate = result.MinDate;
        MinDay = result.MinDay;
        MaxDay = result.MaxDay > result.MinDay ? result.MaxDay : result.MinDay + 1.0;

        double rMin = result.MinReps;
        double rMax = result.MaxReps;
        if (rMax <= rMin)
        {
            rMin -= 1;
            rMax += 1;
        }
        MinReps = rMin;
        MaxReps = rMax;

        // Add slight vertical padding so spheres and peaks sit comfortably inside the cage
        double wSpan = Math.Max(5.0, result.MaxWeight - result.MinWeight);
        MinWeight = Math.Max(0, Math.Floor((result.MinWeight - wSpan * 0.06) / 5.0) * 5.0);
        MaxWeight = Math.Ceiling((result.MaxWeight + wSpan * 0.08) / 5.0) * 5.0;
        if (MaxWeight <= MinWeight) MaxWeight = MinWeight + 10;
    }

    public double MapX(double dayOffset) =>
        (dayOffset - MinDay) / (MaxDay - MinDay) * SizeX;

    public double MapY(double reps) =>
        (reps - MinReps) / (MaxReps - MinReps) * SizeY;

    public double MapZ(double weight) =>
        (weight - MinWeight) / (MaxWeight - MinWeight) * SizeZ;

    public double UnmapX(double worldX) =>
        MinDay + (worldX / SizeX) * (MaxDay - MinDay);

    public double UnmapY(double worldY) =>
        MinReps + (worldY / SizeY) * (MaxReps - MinReps);

    public double UnmapZ(double worldZ) =>
        MinWeight + (worldZ / SizeZ) * (MaxWeight - MinWeight);

    public Point3D Map(double dayOffset, double reps, double weight) =>
        new(MapX(dayOffset), MapY(reps), MapZ(weight));

    public DateOnly DayOffsetToDate(double dayOffset) =>
        OriginDate.AddDays((int)Math.Round(dayOffset));

    public static Point3D CenterPoint => new(SizeX * 0.5, SizeY * 0.5, SizeZ * 0.42);
}
