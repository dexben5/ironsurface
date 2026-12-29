using CommunityToolkit.Mvvm.ComponentModel;
using IronSurface.Core.Models;
using IronSurface.Data;

namespace IronSurface.App.ViewModels;

public sealed partial class ExerciseItemViewModel : ObservableObject
{
    public Exercise Exercise { get; }
    public int Id => Exercise.Id;
    public string Name => Exercise.Name;
    public string MuscleGroup => Exercise.MuscleGroup;
    public string Equipment => Exercise.Equipment;
    public int WorkingSetCount { get; }
    public double BestWeightKg { get; }
    public DateOnly? LastPerformed { get; }

    public string BadgeText { get; }

    public ExerciseItemViewModel(ExerciseSummary summary, WeightUnit unit)
    {
        Exercise = summary.Exercise;
        WorkingSetCount = summary.WorkingSetCount;
        BestWeightKg = summary.BestWeightKg;
        LastPerformed = summary.LastPerformed;

        string unitLabel = WeightConverter.UnitLabel(unit);
        double bestDisplay = WeightConverter.ToDisplay(BestWeightKg, unit);
        BadgeText = WorkingSetCount > 0
            ? $"PR {bestDisplay:0} {unitLabel} · {WorkingSetCount} sets"
            : "No working sets yet";
    }
}
