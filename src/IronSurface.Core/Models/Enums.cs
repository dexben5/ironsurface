namespace IronSurface.Core.Models;

public enum WeightUnit
{
    Lb,
    Kg
}

public enum SurfaceAggregation
{
    MaxWeight,
    AverageWeight
}

public enum ColormapType
{
    Viridis,
    CyanAmber,
    Plasma,
    EmeraldGold
}

public enum ExtrapolationMode
{
    ConfidenceFade,
    ConvexHullClip,
    FullSurface
}

public enum DateRangeFilter
{
    All,
    OneMonth,
    ThreeMonths,
    SixMonths,
    OneYear
}

public enum SurfaceMode
{
    Empty,
    PointsOnly,
    Line,
    Ribbon,
    Surface
}
