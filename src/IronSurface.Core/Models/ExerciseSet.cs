namespace IronSurface.Core.Models;

public sealed class ExerciseSet
{
    public int Id { get; set; }
    public int ExerciseId { get; set; }
    public DateOnly PerformedAt { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public int Reps { get; set; }
    public double WeightKg { get; set; }
    public double? Rpe { get; set; }
    public bool IsWarmup { get; set; }
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
