namespace IronSurface.Core.Models;

public static class WeightConverter
{
    public const double KgToLbFactor = 2.2046226218487757;

    public static double KgToLb(double kg) => kg * KgToLbFactor;
    public static double LbToKg(double lb) => lb / KgToLbFactor;

    public static double ToDisplay(double weightKg, WeightUnit unit) =>
        unit == WeightUnit.Lb ? KgToLb(weightKg) : weightKg;

    public static double ToKg(double displayValue, WeightUnit unit) =>
        unit == WeightUnit.Lb ? LbToKg(displayValue) : displayValue;

    public static string UnitLabel(WeightUnit unit) =>
        unit == WeightUnit.Lb ? "lb" : "kg";
}
