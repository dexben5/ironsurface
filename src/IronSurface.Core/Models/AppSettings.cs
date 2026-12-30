namespace IronSurface.Core.Models;

public sealed class AppSettings
{
    public WeightUnit PreferredUnit { get; set; } = WeightUnit.Lb;
    public ColormapType Colormap { get; set; } = ColormapType.Viridis;
    public ExtrapolationMode Extrapolation { get; set; } = ExtrapolationMode.ConfidenceFade;
    public SurfaceAggregation Aggregation { get; set; } = SurfaceAggregation.MaxWeight;
    public bool ShowPoints { get; set; } = true;
    public bool ShowWireframe { get; set; } = false;
    public bool ShowContours { get; set; } = true;
    public bool ShowDropLines { get; set; } = true;
    public bool ShowCrosshair { get; set; } = true;
    public double Smoothing { get; set; } = 0.25;
    public int? LastExerciseId { get; set; }
    public bool IsDarkMode { get; set; } = false;
}
