using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using IronSurface.Core.Models;

namespace IronSurface.App.Views;

public partial class LogSetDialog : Window
{
    private readonly WeightUnit _unit;
    private readonly Func<int, ExerciseSet?> _getLastSet;

    public int SelectedExerciseId { get; private set; }
    public DateOnly PerformedAt { get; private set; }
    public double WeightValue { get; private set; }
    public int Reps { get; private set; }
    public int SetCount { get; private set; }
    public string Notes { get; private set; } = string.Empty;

    public LogSetDialog(
        IReadOnlyList<Exercise> exercises,
        int? preselectedExerciseId,
        WeightUnit unit,
        Func<int, ExerciseSet?> getLastSet)
    {
        InitializeComponent();
        _unit = unit;
        _getLastSet = getLastSet;

        WeightLabel.Text = $"Weight ({WeightConverter.UnitLabel(unit)})";
        DateBox.SelectedDate = DateTime.Today;
        ExerciseBox.ItemsSource = exercises;

        var initial = preselectedExerciseId.HasValue
            ? exercises.FirstOrDefault(e => e.Id == preselectedExerciseId.Value)
            : exercises.FirstOrDefault();
        ExerciseBox.SelectedItem = initial ?? exercises.FirstOrDefault();

        PrefillFromLastSet();
        Loaded += (_, _) =>
        {
            WeightBox.Focus();
            WeightBox.SelectAll();
        };
    }

    private void OnExerciseSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PrefillFromLastSet();
    }

    private void OnRepeatLastClick(object sender, RoutedEventArgs e)
    {
        DateBox.SelectedDate = DateTime.Today;
        PrefillFromLastSet();
    }

    private void PrefillFromLastSet()
    {
        if (ExerciseBox.SelectedItem is not Exercise ex)
        {
            RepeatLastBtn.IsEnabled = false;
            return;
        }

        var last = _getLastSet(ex.Id);
        RepeatLastBtn.IsEnabled = last != null;
        if (last != null)
        {
            WeightBox.Text = WeightConverter.ToDisplay(last.WeightKg, _unit).ToString("0.#");
            RepsBox.Text = last.Reps.ToString();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(WeightBox.Text)) WeightBox.Text = _unit == WeightUnit.Kg ? "60" : "135";
            if (string.IsNullOrWhiteSpace(RepsBox.Text)) RepsBox.Text = "5";
        }
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (ExerciseBox.SelectedItem is not Exercise ex)
        {
            MessageBox.Show(this, "Please select an exercise.", "Required", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string weightText = WeightBox.Text.Trim();
        if (!(double.TryParse(weightText, NumberStyles.Float, CultureInfo.CurrentCulture, out double weight) ||
              double.TryParse(weightText, NumberStyles.Float, CultureInfo.InvariantCulture, out weight)) ||
            weight < 0 || double.IsNaN(weight) || double.IsInfinity(weight))
        {
            MessageBox.Show(this, "Enter a non-negative number for weight (use 0 for bodyweight).", "Invalid Weight", MessageBoxButton.OK, MessageBoxImage.Information);
            WeightBox.Focus();
            return;
        }

        if (!int.TryParse(RepsBox.Text.Trim(), out int reps) || reps <= 0)
        {
            MessageBox.Show(this, "Enter a positive whole number for reps.", "Invalid Reps", MessageBoxButton.OK, MessageBoxImage.Information);
            RepsBox.Focus();
            return;
        }

        if (!int.TryParse(SetCountBox.Text.Trim(), out int setCount) || setCount <= 0 || setCount > 50)
        {
            MessageBox.Show(this, "Enter a whole number between 1 and 50 for sets.", "Invalid Set Count", MessageBoxButton.OK, MessageBoxImage.Information);
            SetCountBox.Focus();
            SetCountBox.SelectAll();
            return;
        }

        SelectedExerciseId = ex.Id;
        PerformedAt = DateOnly.FromDateTime(DateBox.SelectedDate ?? DateTime.Today);
        WeightValue = weight;
        Reps = reps;
        SetCount = setCount;
        Notes = NotesBox.Text.Trim();
        DialogResult = true;
    }
}
