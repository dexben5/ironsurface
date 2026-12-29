namespace IronSurface.Core.Surface;

public static class LinearSolver
{
    /// <summary>
    /// Solves A * x = b using Gaussian elimination with partial pivoting.
    /// Does not mutate input arrays. Returns null if the matrix is singular or ill-conditioned.
    /// </summary>
    public static double[]? Solve(double[,] a, double[] b)
    {
        int n = b.Length;
        if (a.GetLength(0) != n || a.GetLength(1) != n)
            throw new ArgumentException("Matrix dimensions must match vector length.");

        var m = new double[n, n];
        var rhs = new double[n];
        Array.Copy(a, m, a.Length);
        Array.Copy(b, rhs, n);

        for (int col = 0; col < n; col++)
        {
            int pivotRow = col;
            double maxAbs = Math.Abs(m[col, col]);
            for (int row = col + 1; row < n; row++)
            {
                double val = Math.Abs(m[row, col]);
                if (val > maxAbs)
                {
                    maxAbs = val;
                    pivotRow = row;
                }
            }

            if (maxAbs < 1e-12 || double.IsNaN(maxAbs) || double.IsInfinity(maxAbs))
                return null;

            if (pivotRow != col)
            {
                for (int k = col; k < n; k++)
                    (m[col, k], m[pivotRow, k]) = (m[pivotRow, k], m[col, k]);
                (rhs[col], rhs[pivotRow]) = (rhs[pivotRow], rhs[col]);
            }

            double pivot = m[col, col];
            for (int row = col + 1; row < n; row++)
            {
                double factor = m[row, col] / pivot;
                if (factor == 0) continue;
                m[row, col] = 0;
                for (int k = col + 1; k < n; k++)
                    m[row, k] -= factor * m[col, k];
                rhs[row] -= factor * rhs[col];
            }
        }

        var x = new double[n];
        for (int row = n - 1; row >= 0; row--)
        {
            double sum = rhs[row];
            for (int k = row + 1; k < n; k++)
                sum -= m[row, k] * x[k];
            double val = sum / m[row, row];
            if (double.IsNaN(val) || double.IsInfinity(val))
                return null;
            x[row] = val;
        }

        return x;
    }
}
