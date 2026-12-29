using CommunityToolkit.Mvvm.ComponentModel;
using IronSurface.Core.Analytics;
using IronSurface.Core.Models;

namespace IronSurface.App.ViewModels;

public sealed class SetRowViewModel : ObservableObject
{
    public ExerciseSet Model { get; }
    public int Id => Model.Id;
    public WeightUnit DisplayUnit { get; }

    public DateTime PerformedDateTime
    {
        get => Model.PerformedAt.ToDateTime(TimeOnly.MinValue);
        set
        {
            var d = DateOnly.FromDateTime(value);
            if (Model.PerformedAt != d)
            {
                Model.PerformedAt = d;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DateText));
                _onChanged?.Invoke(Model);
            }
        }
    }

    public string DateText => Model.PerformedAt.ToString("yyyy-MM-dd");

    public int Reps
    {
        get => Model.Reps;
        set
        {
            if (value > 0 && Model.Reps != value)
            {
                Model.Reps = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Est1RmText));
                _onChanged?.Invoke(Model);
            }
        }
    }

    public double WeightDisplay
    {
        get => Math.Round(WeightConverter.ToDisplay(Model.WeightKg, DisplayUnit), 1);
        set
        {
            if (value >= 0)
            {
                Model.WeightKg = WeightConverter.ToKg(value, DisplayUnit);
                OnPropertyChanged();
                OnPropertyChanged(nameof(Est1RmText));
                _onChanged?.Invoke(Model);
            }
        }
    }

    public double? Rpe
    {
        get => Model.Rpe;
        set
        {
            if (Model.Rpe != value)
            {
                Model.Rpe = value;
                OnPropertyChanged();
                _onChanged?.Invoke(Model);
            }
        }
    }

    public bool IsWarmup
    {
        get => Model.IsWarmup;
        set
        {
            if (Model.IsWarmup != value)
            {
                Model.IsWarmup = value;
                OnPropertyChanged();
                _onChanged?.Invoke(Model);
            }
        }
    }

    public string Notes
    {
        get => Model.Notes;
        set
        {
            if (Model.Notes != value)
            {
                Model.Notes = value;
                OnPropertyChanged();
                _onChanged?.Invoke(Model);
            }
        }
    }

    public string Est1RmText
    {
        get
        {
            double w = WeightConverter.ToDisplay(Model.WeightKg, DisplayUnit);
            return $"{E1rmCalculator.Epley(w, Model.Reps):0}";
        }
    }

    private readonly Action<ExerciseSet>? _onChanged;

    public SetRowViewModel(ExerciseSet model, WeightUnit displayUnit, Action<ExerciseSet>? onChanged)
    {
        Model = model;
        DisplayUnit = displayUnit;
        _onChanged = onChanged;
    }
}
