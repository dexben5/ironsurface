using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using IronSurface.App.Rendering;
using IronSurface.App.ViewModels;
using IronSurface.Core.Analytics;
using IronSurface.Core.Models;
using IronSurface.Core.Surface;
using Microsoft.Win32;

namespace IronSurface.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private Dictionary<GeometryModel3D, DataPoint3D> _hitMap = new();

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = _vm;

        _vm.SceneUpdated += OnSceneUpdated;
        _vm.CameraPresetRequested += OnCameraPresetRequested;
        _vm.ExportPngRequested += OnExportPngRequested;
        _vm.StatusNotification += (title, msg) =>
            MessageBox.Show(this, msg, title, MessageBoxButton.OK, MessageBoxImage.Information);

        // Apply clean initial Z-up isometric view
        Loaded += (_, _) =>
        {
            ApplyCameraPreset(CameraPreset.Isometric, animate: false);
            _vm.ScheduleSurfaceRebuild();
        };
    }

    private void OnSceneUpdated(BuiltScene scene, SurfaceResult result)
    {
        CageVisual.Content = scene.CageGroup;
        SurfaceVisual.Content = scene.SurfaceGroup;
        PointsVisual.Content = scene.PointsGroup;
        _hitMap = scene.PointHitMap;

        LabelsVisual.Children.Clear();
        foreach (var label in scene.Labels)
            LabelsVisual.Children.Add(label);

        PointTooltip.Visibility = Visibility.Collapsed;
    }

    private void OnCameraPresetRequested(CameraPreset preset) =>
        ApplyCameraPreset(preset, animate: true);

    private void ApplyCameraPreset(CameraPreset preset, bool animate)
    {
        var (pos, look, up) = CameraPresets.Get(preset);
        Viewport.SetView(pos, look, up, animate ? 380 : 0);
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (_hitMap.Count == 0 || e.LeftButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed)
        {
            PointTooltip.Visibility = Visibility.Collapsed;
            return;
        }

        Point pos = e.GetPosition(Viewport);
        var hit = VisualTreeHelper.HitTest(Viewport, pos);
        if (hit is RayMeshGeometry3DHitTestResult meshHit &&
            meshHit.ModelHit is GeometryModel3D model &&
            _hitMap.TryGetValue(model, out var pt))
        {
            string u = _vm.UnitLabel;
            double e1rm = E1rmCalculator.Epley(pt.WeightDisplay, pt.Reps);
            TooltipHeader.Text = $"{pt.Date:MMM d, yyyy}  ·  {pt.Reps} reps @ {pt.WeightDisplay:0.#} {u}";
            TooltipBody.Text = $"Est. 1RM: {e1rm:0.#} {u}" + (pt.SetCount > 1 ? $"  ·  {pt.SetCount} sets aggregated" : "");

            var parts = new List<string>();
            if (pt.RepresentativeSet.Rpe.HasValue)
                parts.Add($"RPE {pt.RepresentativeSet.Rpe.Value:0.#}");
            if (pt.RepresentativeSet.IsWarmup)
                parts.Add("Warm-up");
            if (!string.IsNullOrWhiteSpace(pt.RepresentativeSet.Notes))
                parts.Add(pt.RepresentativeSet.Notes);

            TooltipMeta.Text = string.Join(" · ", parts);
            TooltipMeta.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            // Keep tooltip inside viewport bounds
            double left = pos.X + 16;
            double top = pos.Y + 14;
            if (left + 260 > Viewport.ActualWidth) left = Math.Max(8, pos.X - 250);
            if (top + 88 > Viewport.ActualHeight) top = Math.Max(8, pos.Y - 82);

            Canvas.SetLeft(PointTooltip, left);
            Canvas.SetTop(PointTooltip, top);
            PointTooltip.Visibility = Visibility.Visible;
        }
        else
        {
            PointTooltip.Visibility = Visibility.Collapsed;
        }
    }

    private void OnViewportMouseLeave(object sender, MouseEventArgs e) =>
        PointTooltip.Visibility = Visibility.Collapsed;

    private void OnAddExerciseClick(object sender, RoutedEventArgs e)
    {
        var dlg = new NewExerciseDialog { Owner = this };
        if (dlg.ShowDialog() == true)
            _vm.AddExercise(dlg.ExerciseName, dlg.MuscleGroup, dlg.Equipment, dlg.Notes);
    }

    private void OnExerciseSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = ExerciseListBox.SelectedItems.OfType<ExerciseItemViewModel>().ToList();
        _vm.UpdateSelectionState(selected);
    }

    private void OnDeleteExerciseClick(object sender, RoutedEventArgs e)
    {
        var selected = _vm.GetSelectedExercises();
        if (selected.Count == 0 && _vm.SelectedExercise == null) return;

        string prompt = selected.Count > 1
            ? $"Delete {selected.Count} selected exercises and all of their logged sets?"
            : $"Delete '{(selected.Count == 1 ? selected[0].Name : _vm.SelectedExercise!.Name)}' and all of its logged sets?";

        var res = MessageBox.Show(
            this,
            prompt,
            "Confirm Delete",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (res == MessageBoxResult.Yes)
            _vm.DeleteSelectedExercises();
    }

    private void OnDeleteAllExercisesClick(object sender, RoutedEventArgs e)
    {
        if (_vm.TotalExerciseCount == 0) return;

        var res = MessageBox.Show(
            this,
            $"Delete ALL {_vm.TotalExerciseCount} exercises and all logged sets? This cannot be undone.",
            "Confirm Delete All",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (res == MessageBoxResult.Yes)
            _vm.DeleteAllExercises();
    }

    private void OnImportCsvClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import Workout CSV",
            Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            _vm.ImportCsv(dlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not import CSV:\n{ex.Message}", "Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Export Workout Backup CSV",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = $"IronSurface_Backup_{DateTime.Today:yyyy-MM-dd}.csv"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            _vm.ExportCsv(dlg.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export CSV:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnExportPngRequested()
    {
        var dlg = new SaveFileDialog
        {
            Title = "Save 3D Surface Image",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"{SanitizeFileName(_vm.SelectedExercise?.Name ?? "Surface")}_3D_{DateTime.Today:yyyy-MM-dd}.png"
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            int w = Math.Max(1, (int)Math.Round(Viewport.ActualWidth));
            int h = Math.Max(1, (int)Math.Round(Viewport.ActualHeight));
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);

            // Paint dark background behind the transparent viewport snapshot
            var visual = new DrawingVisual();
            using (var ctx = visual.RenderOpen())
            {
                ctx.DrawRectangle(new SolidColorBrush(Color.FromRgb(13, 17, 23)), null, new Rect(0, 0, w, h));
                ctx.DrawRectangle(new VisualBrush(Viewport), null, new Rect(0, 0, w, h));
            }
            rtb.Render(visual);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(dlg.FileName);
            encoder.Save(fs);
            _vm.StatusText = $"Saved 3D snapshot to {Path.GetFileName(dlg.FileName)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save PNG:\n{ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Replace(' ', '_');
    }
}
