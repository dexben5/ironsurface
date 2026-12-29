namespace IronSurface.Core.Surface;

/// <summary>
/// Thin-Plate Spline (TPS) radial basis function interpolator with affine trend and
/// diagonal regularization lambda for smooth, noise-tolerant 3D surface reconstruction.
/// </summary>
public sealed class TpsRbfInterpolator
{
    private readonly double[] _px;
    private readonly double[] _py;
    private readonly double[] _weights; // length n
    private readonly double _a0, _ax, _ay;

    private TpsRbfInterpolator(double[] px, double[] py, double[] weights, double a0, double ax, double ay)
    {
        _px = px;
        _py = py;
        _weights = weights;
        _a0 = a0;
        _ax = ax;
        _ay = ay;
    }

    public static double Kernel(double r2)
    {
        if (r2 <= 1e-24) return 0.0;
        return 0.5 * r2 * Math.Log(r2); // equivalent to r^2 * ln(r)
    }

    /// <summary>
    /// Fits a TPS surface z = f(x, y) on normalized points (x, y typically in [0, 1]).
    /// Returns null if points are degenerate/collinear and cannot define a 2D plane.
    /// </summary>
    public static TpsRbfInterpolator? Fit(
        IReadOnlyList<(double X, double Y, double Z)> points,
        double lambda)
    {
        int n = points.Count;
        if (n < 3) return null;

        int size = n + 3;
        var a = new double[size, size];
        var b = new double[size];

        var px = new double[n];
        var py = new double[n];
        double meanZ = 0;

        for (int i = 0; i < n; i++)
        {
            px[i] = points[i].X;
            py[i] = points[i].Y;
            meanZ += points[i].Z;
        }
        meanZ /= n;

        // Center Z around mean for better numerical stability
        for (int i = 0; i < n; i++)
            b[i] = points[i].Z - meanZ;

        // Fill kernel block K + lambda*I
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                double dx = px[i] - px[j];
                double dy = py[i] - py[j];
                double k = Kernel(dx * dx + dy * dy);
                a[i, j] = k;
                a[j, i] = k;
            }
            a[i, i] = Math.Max(lambda, 1e-9);
        }

        // Affine tail P = [1, x, y]
        for (int i = 0; i < n; i++)
        {
            a[i, n] = 1.0;
            a[i, n + 1] = px[i];
            a[i, n + 2] = py[i];

            a[n, i] = 1.0;
            a[n + 1, i] = px[i];
            a[n + 2, i] = py[i];
        }

        var sol = LinearSolver.Solve(a, b);
        if (sol == null)
        {
            // Retry once with stronger regularization before falling back
            double retryLambda = Math.Max(lambda * 100.0, 1e-3);
            for (int i = 0; i < n; i++)
                a[i, i] = retryLambda;
            sol = LinearSolver.Solve(a, b);
            if (sol == null) return null;
        }

        var weights = new double[n];
        Array.Copy(sol, 0, weights, 0, n);
        return new TpsRbfInterpolator(px, py, weights, sol[n] + meanZ, sol[n + 1], sol[n + 2]);
    }

    public double Evaluate(double x, double y)
    {
        double sum = _a0 + _ax * x + _ay * y;
        for (int i = 0; i < _px.Length; i++)
        {
            double dx = x - _px[i];
            double dy = y - _py[i];
            sum += _weights[i] * Kernel(dx * dx + dy * dy);
        }
        return sum;
    }

    /// <summary>
    /// Smooth 1D interpolation for collinear data (e.g., all sets at 5 reps over time),
    /// using a regularized linear + cubic kernel r^3.
    /// </summary>
    public static Func<double, double>? Fit1D(
        IReadOnlyList<(double T, double Z)> points,
        double lambda)
    {
        int n = points.Count;
        if (n == 0) return null;
        if (n == 1)
        {
            double z0 = points[0].Z;
            return _ => z0;
        }

        int size = n + 2;
        var a = new double[size, size];
        var b = new double[size];
        var pt = new double[n];
        double meanZ = points.Average(p => p.Z);

        for (int i = 0; i < n; i++)
        {
            pt[i] = points[i].T;
            b[i] = points[i].Z - meanZ;
        }

        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                double d = Math.Abs(pt[i] - pt[j]);
                double k = d * d * d;
                a[i, j] = k;
                a[j, i] = k;
            }
            a[i, i] = Math.Max(lambda, 1e-9);
            a[i, n] = 1.0;
            a[i, n + 1] = pt[i];
            a[n, i] = 1.0;
            a[n + 1, i] = pt[i];
        }

        var sol = LinearSolver.Solve(a, b);
        if (sol == null) return null;

        var w = new double[n];
        Array.Copy(sol, 0, w, 0, n);
        double c0 = sol[n] + meanZ;
        double c1 = sol[n + 1];

        return t =>
        {
            double sum = c0 + c1 * t;
            for (int i = 0; i < n; i++)
            {
                double d = Math.Abs(t - pt[i]);
                sum += w[i] * d * d * d;
            }
            return sum;
        };
    }
}
