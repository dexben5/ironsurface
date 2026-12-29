namespace IronSurface.Core.Analytics;

public static class E1rmCalculator
{
    public static double Epley(double weight, int reps)
    {
        if (reps <= 0 || weight <= 0) return 0;
        if (reps == 1) return weight;
        return weight * (1.0 + reps / 30.0);
    }

    public static double Brzycki(double weight, int reps)
    {
        if (reps <= 0 || weight <= 0) return 0;
        if (reps == 1) return weight;
        var capped = Math.Min(reps, 30);
        return weight * 36.0 / (37.0 - capped);
    }
}
