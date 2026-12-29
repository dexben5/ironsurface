namespace IronSurface.Core.Surface;

public readonly record struct Point2D(double X, double Y);

public static class ConvexHull2D
{
    public static IReadOnlyList<Point2D> Compute(IReadOnlyList<Point2D> points)
    {
        if (points.Count <= 2) return points;

        var sorted = points
            .Distinct()
            .OrderBy(p => p.X)
            .ThenBy(p => p.Y)
            .ToList();

        if (sorted.Count <= 2) return sorted;

        var lower = new List<Point2D>(sorted.Count);
        foreach (var p in sorted)
        {
            while (lower.Count >= 2 && Cross(lower[^2], lower[^1], p) <= 0)
                lower.RemoveAt(lower.Count - 1);
            lower.Add(p);
        }

        var upper = new List<Point2D>(sorted.Count);
        for (int i = sorted.Count - 1; i >= 0; i--)
        {
            var p = sorted[i];
            while (upper.Count >= 2 && Cross(upper[^2], upper[^1], p) <= 0)
                upper.RemoveAt(upper.Count - 1);
            upper.Add(p);
        }

        lower.RemoveAt(lower.Count - 1);
        upper.RemoveAt(upper.Count - 1);
        lower.AddRange(upper);
        return lower;
    }

    public static bool Contains(IReadOnlyList<Point2D> hull, Point2D pt, double tolerance = 1e-3)
    {
        if (hull.Count < 3) return false;

        int n = hull.Count;
        for (int i = 0; i < n; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % n];
            double cross = Cross(a, b, pt);
            double edgeLen = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            if (edgeLen > 1e-12 && cross / edgeLen < -tolerance)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Returns the exact Euclidean distance from <paramref name="pt"/> to the convex hull polygon,
    /// or 0 if the point lies inside or on the boundary. Smooth (C0) everywhere, making
    /// exp(-d^2 / 2*sigma^2) C1-smooth across the entire hull boundary with zero cliffs.
    /// </summary>
    public static double DistanceOutside(IReadOnlyList<Point2D> hull, Point2D pt)
    {
        if (hull.Count == 0) return 0.0;
        if (hull.Count == 1)
            return Math.Sqrt((pt.X - hull[0].X) * (pt.X - hull[0].X) + (pt.Y - hull[0].Y) * (pt.Y - hull[0].Y));
        if (hull.Count >= 3 && Contains(hull, pt, tolerance: 0.0))
            return 0.0;

        double minDistSq = double.PositiveInfinity;
        int n = hull.Count;
        for (int i = 0; i < n; i++)
        {
            var a = hull[i];
            var b = hull[(i + 1) % n];
            double d2 = DistanceToSegmentSq(pt, a, b);
            if (d2 < minDistSq) minDistSq = d2;
        }
        return Math.Sqrt(minDistSq);
    }

    private static double DistanceToSegmentSq(Point2D p, Point2D a, Point2D b)
    {
        double abx = b.X - a.X;
        double aby = b.Y - a.Y;
        double lenSq = abx * abx + aby * aby;
        if (lenSq <= 1e-18)
        {
            double dx0 = p.X - a.X;
            double dy0 = p.Y - a.Y;
            return dx0 * dx0 + dy0 * dy0;
        }

        double t = Math.Clamp(((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lenSq, 0.0, 1.0);
        double cx = a.X + t * abx;
        double cy = a.Y + t * aby;
        double dx = p.X - cx;
        double dy = p.Y - cy;
        return dx * dx + dy * dy;
    }

    private static double Cross(Point2D o, Point2D a, Point2D b) =>
        (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
}
