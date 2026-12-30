namespace IronSurface.Core.Surface;

/// <summary>
/// Factored gym strength surface model:
///   W(t, r) = S(t) * d(r; k) + alpha(s) * R(t, r)
/// where:
///   - S(t) is a smooth 1D strength trend across normalized date t in [0, 1],
///   - d(r; k) = 1 / (1 + k * r) is a smooth, strictly decreasing rep-decay curve learned
///     directly from the exercise's own logged sets (k >= 0),
///   - R(t, r) is a regularized 2D TPS residual that pulls the surface toward actual training
///     phases/clusters without creating artificial flat PAVA shelves or wild overshoot.
/// </summary>
internal sealed class FactoredSurfaceModel
{
    private readonly Func<double, double> _strengthTrend;
    private readonly double _decayK;
    private readonly TpsRbfInterpolator? _residualInterp;
    private readonly double _residualBlend;
    private readonly double _maxAbsResidual;

    public double DecayK => _decayK;
    public double ResidualBlend => _residualBlend;

    private FactoredSurfaceModel(
        Func<double, double> strengthTrend,
        double decayK,
        TpsRbfInterpolator? residualInterp,
        double residualBlend,
        double maxAbsResidual)
    {
        _strengthTrend = strengthTrend;
        _decayK = decayK;
        _residualInterp = residualInterp;
        _residualBlend = residualBlend;
        _maxAbsResidual = maxAbsResidual;
    }

    public static double RepDecay(double normReps, double k) => 1.0 / (1.0 + k * normReps);

    /// <summary>
    /// Fits the factored base model S(t) * d(r; k) and smooth residual R(t, r) to normalized
    /// points (X = normalized date [0..1], Y = normalized reps [0..1], Z = weight).
    /// </summary>
    public static FactoredSurfaceModel? Fit(
        IReadOnlyList<(double X, double Y, double Z)> normPoints,
        double smoothing,
        double repSpan,
        double wSpan)
    {
        int n = normPoints.Count;
        if (n < 3) return null;

        double s = Math.Clamp(smoothing, 0.0, 1.0);
        double safeWSpan = Math.Max(1.0, wSpan);

        // Smooth trend regularization for S(t): tight enough to follow real progression & deloads,
        // smooth enough to avoid chasing single-session noise.
        double trendLambda = Math.Max(0.004, 0.015 * Math.Max(0.5, n / 25.0));

        // Gentle prior around ~2.5% decline per rep so heavily time-confounded sparse datasets
        // keep a natural downward slope instead of collapsing flat to k = 0.
        double kMax = Math.Clamp(repSpan * 0.14, 0.45, 2.2);
        double kPrior = Math.Clamp(repSpan * 0.028, 0.06, Math.Min(0.8, kMax * 0.65));
        double priorWeight = 0.012 * n * safeWSpan * safeWSpan;

        double bestK = kPrior;
        double bestObj = double.PositiveInfinity;
        Func<double, double>? bestTrend = null;

        // Coarse search over k in [0, kMax]
        const int coarseSteps = 18;
        double step = kMax / coarseSteps;
        for (int idx = 0; idx <= coarseSteps; idx++)
        {
            double k = idx * step;
            var candidate = EvaluateDecayCandidate(normPoints, k, trendLambda, kPrior, priorWeight);
            if (candidate.Trend != null && candidate.Objective < bestObj)
            {
                bestObj = candidate.Objective;
                bestK = k;
                bestTrend = candidate.Trend;
            }
        }

        // Local refinement around bestK
        double refineLo = Math.Max(0.0, bestK - step);
        double refineHi = Math.Min(kMax, bestK + step);
        const int refineSteps = 10;
        for (int idx = 0; idx <= refineSteps; idx++)
        {
            double k = refineLo + (refineHi - refineLo) * idx / refineSteps;
            var candidate = EvaluateDecayCandidate(normPoints, k, trendLambda, kPrior, priorWeight);
            if (candidate.Trend != null && candidate.Objective < bestObj)
            {
                bestObj = candidate.Objective;
                bestK = k;
                bestTrend = candidate.Trend;
            }
        }

        if (bestTrend == null)
            return null;

        // Smooth blend between tight residual fit (s=0 -> 1.0) and pure factored trend (s=1 -> 0.0)
        double residualBlend = s >= 0.999 ? 0.0 : Math.Pow(1.0 - s, 1.2);
        TpsRbfInterpolator? residualInterp = null;
        double maxAbsResidual = 0.0;

        if (residualBlend > 1e-4)
        {
            var residuals = new List<(double X, double Y, double Z)>(n);
            for (int i = 0; i < n; i++)
            {
                var p = normPoints[i];
                double baseZ = bestTrend(p.X) * RepDecay(p.Y, bestK);
                double err = p.Z - baseZ;
                if (Math.Abs(err) > maxAbsResidual)
                    maxAbsResidual = Math.Abs(err);
                residuals.Add((p.X, p.Y, err));
            }

            double resLambda = SurfaceBuilder.SmoothingToLambda(s, n);
            residualInterp = TpsRbfInterpolator.Fit(residuals, resLambda);
        }

        return new FactoredSurfaceModel(bestTrend, bestK, residualInterp, residualBlend, Math.Max(0.5, maxAbsResidual));
    }

    public double EvaluateBase(double nx, double ny) =>
        _strengthTrend(nx) * RepDecay(ny, _decayK);

    public double Evaluate(double nx, double ny)
    {
        double z = EvaluateBase(nx, ny);
        if (_residualInterp != null && _residualBlend > 1e-4)
        {
            double r = _residualInterp.Evaluate(nx, ny);
            // Bound extrapolated residual gently by actual observed max residual so TPS never creates runaway peaks
            double limit = _maxAbsResidual * 1.15;
            r = Math.Clamp(r, -limit, limit);
            z += _residualBlend * r;
        }
        return z;
    }

    private static (Func<double, double>? Trend, double Objective) EvaluateDecayCandidate(
        IReadOnlyList<(double X, double Y, double Z)> normPoints,
        double k,
        double trendLambda,
        double kPrior,
        double priorWeight)
    {
        // Aggregate implied strength s_i = W_i / d(r_i; k) per date bucket so 1D TPS stays well-conditioned
        // even when multiple sets occur on the same day.
        var grouped = normPoints
            .Select(p => (T: p.X, S: p.Z / RepDecay(p.Y, k)))
            .GroupBy(p => Math.Round(p.T, 5))
            .Select(g => (T: g.Key, Z: g.Average(x => x.S)))
            .OrderBy(p => p.T)
            .ToList();

        var trend = TpsRbfInterpolator.Fit1D(grouped, trendLambda);
        if (trend == null)
            return (null, double.PositiveInfinity);

        double sse = 0.0;
        for (int i = 0; i < normPoints.Count; i++)
        {
            var p = normPoints[i];
            double pred = trend(p.X) * RepDecay(p.Y, k);
            double diff = pred - p.Z;
            sse += diff * diff;
        }

        double dk = k - kPrior;
        return (trend, sse + priorWeight * dk * dk);
    }
}
