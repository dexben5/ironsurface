using System.Windows;
using System.Windows.Controls;

namespace IronSurface.App.Views;

public partial class NewExerciseDialog : Window
{
    public string ExerciseName => NameBox.Text.Trim();
    public string MuscleGroup => (MuscleGroupBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Other";
    public string Equipment => (EquipmentBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Barbell";
    public string Notes => NotesBox.Text.Trim();

    public NewExerciseDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            MessageBox.Show(this, "Please enter an exercise name.", "Required", MessageBoxButton.OK, MessageBoxImage.Information);
            NameBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
