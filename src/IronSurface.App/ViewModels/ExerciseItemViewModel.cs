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
    public int WorkingSetCount { get; private set; }
    public double BestWeightKg { get; private set; }
    public DateOnly? LastPerformed { get; private set; }

    private string _badgeText = string.Empty;
    public string BadgeText
    {
        get => _badgeText;
        private set => SetProperty(ref _badgeText, value);
    }

    public ExerciseItemViewModel(ExerciseSummary summary, WeightUnit unit)
    {
        Exercise = summary.Exercise;
        UpdateFrom(summary, unit);
    }

    public void UpdateFrom(ExerciseSummary summary, WeightUnit unit)
    {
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
