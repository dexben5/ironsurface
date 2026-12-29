namespace IronSurface.Core.Surface;

/// <summary>
/// Extracts iso-weight contour line segments from a regular 2D height grid using Marching Squares.
/// </summary>
public static class ContourBuilder
{
    public static double ChooseNiceStep(double range, int targetLines = 7)
    {
        if (range <= 1e-6) return 10;
        double rough = range / Math.Max(2, targetLines);
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        double residual = rough / magnitude;

        double nice = residual switch
        {
            <= 1.5 => 1.0,
            <= 3.0 => 2.5,
            <= 7.0 => 5.0,
            _ => 10.0
        };

        return nice * magnitude;
    }

    public static IReadOnlyList<ContourSegment3D> Build(
        double[] xCoords,
        double[] yCoords,
        double[,] heights,
        bool[,]? mask = null,
        int targetLines = 7)
    {
        int gx = xCoords.Length;
        int gy = yCoords.Length;
        if (gx < 2 || gy < 2) return Array.Empty<ContourSegment3D>();

        double minZ = double.PositiveInfinity;
        double maxZ = double.NegativeInfinity;

        for (int i = 0; i < gx; i++)
        {
            for (int j = 0; j < gy; j++)
            {
                if (mask != null && !mask[i, j]) continue;
                double z = heights[i, j];
                if (double.IsNaN(z) || double.IsInfinity(z)) continue;
                if (z < minZ) minZ = z;
                if (z > maxZ) maxZ = z;
            }
        }

        if (minZ >= maxZ || double.IsInfinity(minZ))
            return Array.Empty<ContourSegment3D>();

        double step = ChooseNiceStep(maxZ - minZ, targetLines);
        double startLevel = Math.Ceiling(minZ / step) * step;

        var segments = new List<ContourSegment3D>();

        for (double level = startLevel; level < maxZ; level += step)
        {
            for (int i = 0; i < gx - 1; i++)
            {
                for (int j = 0; j < gy - 1; j++)
                {
                    if (mask != null && !(mask[i, j] && mask[i + 1, j] && mask[i + 1, j + 1] && mask[i, j + 1]))
                        continue;

                    double z0 = heights[i, j];         // bottom-left
                    double z1 = heights[i + 1, j];     // bottom-right
                    double z2 = heights[i + 1, j + 1]; // top-right
                    double z3 = heights[i, j + 1];     // top-left

                    int code = 0;
                    if (z0 >= level) code |= 1;
                    if (z1 >= level) code |= 2;
                    if (z2 >= level) code |= 4;
                    if (z3 >= level) code |= 8;

                    if (code == 0 || code == 15) continue;

                    double x0 = xCoords[i];
                    double x1 = xCoords[i + 1];
                    double y0 = yCoords[j];
                    double y1 = yCoords[j + 1];

                    (double X, double Y) Bottom() => (Lerp(x0, x1, z0, z1, level), y0);
                    (double X, double Y) Right() => (x1, Lerp(y0, y1, z1, z2, level));
                    (double X, double Y) Top() => (Lerp(x0, x1, z3, z2, level), y1);
                    (double X, double Y) Left() => (x0, Lerp(y0, y1, z0, z3, level));

                    void Add((double X, double Y) a, (double X, double Y) b) =>
                        segments.Add(new ContourSegment3D(level, a.X, a.Y, level, b.X, b.Y, level));

                    switch (code)
                    {
                        case 1:
                        case 14:
                            Add(Left(), Bottom());
                            break;
                        case 2:
                        case 13:
                            Add(Bottom(), Right());
                            break;
                        case 3:
                        case 12:
                            Add(Left(), Right());
                            break;
                        case 4:
                        case 11:
                            Add(Right(), Top());
                            break;
                        case 5:
                            Add(Left(), Top());
                            Add(Bottom(), Right());
                            break;
                        case 6:
                        case 9:
                            Add(Bottom(), Top());
                            break;
                        case 7:
                        case 8:
                            Add(Left(), Top());
                            break;
                        case 10:
                            Add(Left(), Bottom());
                            Add(Right(), Top());
                            break;
                    }
                }
            }
        }

        return segments;
    }

    private static double Lerp(double a, double b, double za, double zb, double level)
    {
        double denom = zb - za;
        if (Math.Abs(denom) < 1e-12) return 0.5 * (a + b);
        double t = Math.Clamp((level - za) / denom, 0.0, 1.0);
        return a + t * (b - a);
    }
}
