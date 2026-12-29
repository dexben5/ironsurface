namespace IronSurface.Core.Models;

public sealed record SurfaceOptions
{
    public SurfaceAggregation Aggregation { get; init; } = SurfaceAggregation.MaxWeight;
    public double Smoothing { get; init; } = 0.25;
    public int GridX { get; init; } = 64;
    public int GridY { get; init; } = 48;
    public ExtrapolationMode Extrapolation { get; init; } = ExtrapolationMode.ConfidenceFade;
    public bool IncludeWarmups { get; init; } = false;
    public DateOnly? DateFrom { get; init; }
    public DateOnly? DateTo { get; init; }
    public int? MinReps { get; init; }
    public int? MaxReps { get; init; }
    public WeightUnit DisplayUnit { get; init; } = WeightUnit.Lb;
    public int? HighlightRepCount { get; init; }
}
