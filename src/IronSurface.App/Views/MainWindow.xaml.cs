using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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
    private GeometryModel3D? _surfaceMeshModel;
    private SurfaceResult? _currentSurface;
    private CoordinateMapper? _currentMapper;
    private readonly HashSet<string> _collapsedGroups = new(StringComparer.OrdinalIgnoreCase);
    private bool _syncingExpanders;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = _vm;

        _vm.SceneUpdated += OnSceneUpdated;
        _vm.CameraPresetRequested += OnCameraPresetRequested;
        _vm.ExportPngRequested += OnExportPngRequested;

        // Apply clean initial Z-up isometric view
        Loaded += (_, _) =>
        {
            ApplyCameraPreset(CameraPreset.Isometric, animate: false);
            _vm.ScheduleSurfaceRebuild();
        };

        PreviewKeyDown += OnWindowPreviewKeyDown;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N:
                    OnAddExerciseClick(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
                case Key.L:
                    OnLogSetClick(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
                case Key.I:
                    OnImportCsvClick(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
                case Key.E:
                    OnExportCsvClick(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
            }
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            OnExportPngRequested();
            e.Handled = true;
        }
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        string? dir = Path.GetDirectoryName(IronSurface.Data.GymDatabase.GetDefaultDatabasePath());
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
    }

    private void OnViewMenuOpened(object sender, RoutedEventArgs e)
    {
        ToggleRightPanelMenuItem.IsChecked = RightPanelBorder.Visibility == Visibility.Visible;
    }

    private void OnLogSetClick(object sender, RoutedEventArgs e)
    {
        var exercises = _vm.GetAllExercisesOrdered();
        if (exercises.Count == 0)
        {
            ThemedMessageDialog.ShowInfo(this, "Create an exercise first (File → New Exercise).", "No Exercises");
            return;
        }

        var dlg = new LogSetDialog(
            exercises,
            _vm.SelectedExercise?.Id,
            _vm.SelectedUnit,
            _vm.GetLastSetForExercise)
        { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _vm.AddSets(dlg.SelectedExerciseId, dlg.PerformedAt, dlg.WeightValue, dlg.Reps, dlg.SetCount, dlg.Notes);
        }
    }

    private void OnExerciseListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && _vm.HasSelectedExercises)
        {
            OnDeleteExerciseClick(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void OnToggleRightPanelClick(object sender, RoutedEventArgs e)
    {
        bool show = ToggleRightPanelMenuItem.IsChecked;
        RightPanelBorder.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        RightPanelColumn.Width = show ? new GridLength(336) : new GridLength(0);
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnWindowStateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootGrid.Margin = new Thickness(7);
            MaxRestoreGlyph.Data = Geometry.Parse("M 2 0 L 10 0 L 10 8 M 0 2 L 8 2 L 8 10 L 0 10 Z");
        }
        else
        {
            RootGrid.Margin = new Thickness(0);
            MaxRestoreGlyph.Data = Geometry.Parse("M 0 0 L 10 0 L 10 10 L 0 10 Z");
        }
    }

    private void OnSceneUpdated(BuiltScene scene, SurfaceResult result)
    {
        CageVisual.Content = scene.CageGroup;
        SurfaceVisual.Content = scene.SurfaceGroup;
        PointsVisual.Content = scene.PointsGroup;
        CrosshairVisual.Content = null;
        _hitMap = scene.PointHitMap;
        _surfaceMeshModel = scene.SurfaceMeshModel;
        _currentSurface = result;
        _currentMapper = scene.Mapper;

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
        if (e.LeftButton == MouseButtonState.Pressed || e.RightButton == MouseButtonState.Pressed)
        {
            ClearHoverOverlay();
            return;
        }

        Point pos = e.GetPosition(Viewport);

        // Find closest hit among logged data-point spheres and the surface mesh only.
        // Explicitly skip CrosshairVisual (prevents self-occlusion flicker!), CageVisual,
        // LabelsVisual, and decorative overlays like wireframe/contours/drop-lines.
        RayMeshGeometry3DHitTestResult? bestPointHit = null;
        DataPoint3D? bestPointData = null;
        RayMeshGeometry3DHitTestResult? bestSurfaceHit = null;

        HitTestFilterBehavior Filter(DependencyObject potentialHitTestTarget)
        {
            if (ReferenceEquals(potentialHitTestTarget, CrosshairVisual) ||
                ReferenceEquals(potentialHitTestTarget, CageVisual) ||
                ReferenceEquals(potentialHitTestTarget, LabelsVisual))
            {
                return HitTestFilterBehavior.ContinueSkipSelfAndChildren;
            }
            return HitTestFilterBehavior.Continue;
        }

        HitTestResultBehavior Result(HitTestResult result)
        {
            if (result is RayMeshGeometry3DHitTestResult meshHit &&
                meshHit.ModelHit is GeometryModel3D model)
            {
                if (_hitMap.TryGetValue(model, out var dataPt))
                {
                    if (bestPointHit == null || meshHit.DistanceToRayOrigin < bestPointHit.DistanceToRayOrigin)
                    {
                        bestPointHit = meshHit;
                        bestPointData = dataPt;
                    }
                }
                else if (_vm.ShowCrosshair && ReferenceEquals(model, _surfaceMeshModel))
                {
                    if (bestSurfaceHit == null || meshHit.DistanceToRayOrigin < bestSurfaceHit.DistanceToRayOrigin)
                    {
                        bestSurfaceHit = meshHit;
                    }
                }
            }
            return HitTestResultBehavior.Continue;
        }

        VisualTreeHelper.HitTest(Viewport, Filter, Result, new PointHitTestParameters(pos));

        string u = _vm.UnitLabel;

        // 1. Direct hover on a logged data-point sphere (unless clearly occluded behind the surface)
        if (bestPointHit != null && bestPointData != null &&
            (bestSurfaceHit == null || bestPointHit.DistanceToRayOrigin <= bestSurfaceHit.DistanceToRayOrigin + 0.25))
        {
            var pt = bestPointData;
            CrosshairVisual.Content = null;
            TooltipHeader.Text = $"{pt.Date:MMM d, yyyy}  ·  {pt.Reps} reps @ {pt.WeightDisplay:0.#} {u}";
            if (pt.SetCount > 1)
            {
                TooltipBody.Text = $"{pt.SetCount} sets logged";
                TooltipBody.Visibility = Visibility.Visible;
            }
            else
            {
                TooltipBody.Text = string.Empty;
                TooltipBody.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrWhiteSpace(pt.RepresentativeSet.Notes))
            {
                TooltipMeta.Text = pt.RepresentativeSet.Notes;
                TooltipMeta.Visibility = Visibility.Visible;
            }
            else
            {
                TooltipMeta.Text = string.Empty;
                TooltipMeta.Visibility = Visibility.Collapsed;
            }

            PositionTooltip(pos);
            return;
        }

        // 2. Interactive crosshair probe anywhere on the 3D surface mesh
        if (_vm.ShowCrosshair &&
            bestSurfaceHit != null &&
            _currentSurface != null &&
            _currentMapper != null &&
            _currentSurface.Mode is SurfaceMode.Surface or SurfaceMode.Ribbon)
        {
            double dayOffset = _currentMapper.UnmapX(bestSurfaceHit.PointHit.X);
            double repsRaw = _currentMapper.UnmapY(bestSurfaceHit.PointHit.Y);
            double? sampledW = _currentSurface.SampleHeight(dayOffset, repsRaw);
            double weight = sampledW ?? _currentMapper.UnmapZ(bestSurfaceHit.PointHit.Z);

            var probedDate = _currentMapper.DayOffsetToDate(dayOffset);
            var surfacePt = _currentMapper.Map(dayOffset, repsRaw, weight);
            CrosshairVisual.Content = SurfaceSceneBuilder.BuildCrosshair(surfacePt, _vm.IsDarkMode);

            TooltipHeader.Text = $"{probedDate:MMM d, yyyy}  ·  ~{repsRaw:0.#} reps @ {weight:0.#} {u}";

            bool insideHull = _currentSurface.IsInsideHull(dayOffset, repsRaw);
            TooltipBody.Text = insideHull ? "Surface probe (interpolated)" : "Surface probe (extrapolated)";
            TooltipBody.Visibility = Visibility.Visible;

            var nearest = _currentSurface.FindNearestDataPoint(dayOffset, repsRaw);
            if (nearest != null)
            {
                int daysAway = Math.Abs(probedDate.DayNumber - nearest.Date.DayNumber);
                string dayText = daysAway == 0 ? "same day" : $"{daysAway}d away";
                TooltipMeta.Text = $"Nearest: {nearest.Reps} reps @ {nearest.WeightDisplay:0.#} {u} ({nearest.Date:MMM d, yy} · {dayText})";
                TooltipMeta.Visibility = Visibility.Visible;
            }
            else
            {
                TooltipMeta.Text = string.Empty;
                TooltipMeta.Visibility = Visibility.Collapsed;
            }

            PositionTooltip(pos);
            return;
        }

        ClearHoverOverlay();
    }

    private void PositionTooltip(Point pos)
    {
        double left = pos.X + 16;
        double top = pos.Y + 14;
        if (left + 290 > Viewport.ActualWidth) left = Math.Max(8, pos.X - 280);
        if (top + 96 > Viewport.ActualHeight) top = Math.Max(8, pos.Y - 90);

        Canvas.SetLeft(PointTooltip, left);
        Canvas.SetTop(PointTooltip, top);
        PointTooltip.Visibility = Visibility.Visible;
    }

    private void ClearHoverOverlay()
    {
        PointTooltip.Visibility = Visibility.Collapsed;
        CrosshairVisual.Content = null;
    }

    private void OnViewportMouseLeave(object sender, MouseEventArgs e) => ClearHoverOverlay();

    private void OnAddExerciseClick(object sender, RoutedEventArgs e)
    {
        var dlg = new NewExerciseDialog { Owner = this };
        if (dlg.ShowDialog() == true)
            _vm.AddExercise(dlg.ExerciseName, dlg.MuscleGroup, dlg.Notes);
    }

    private void OnExerciseSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = ExerciseListBox.SelectedItems.OfType<ExerciseItemViewModel>().ToList();
        _vm.UpdateSelectionState(selected);
    }

    private void OnGroupExpanderLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander exp || exp.DataContext is not CollectionViewGroup grp) return;
        string name = grp.Name?.ToString() ?? string.Empty;
        _syncingExpanders = true;
        exp.IsExpanded = !string.IsNullOrWhiteSpace(_vm.SearchQuery) || !_collapsedGroups.Contains(name);
        _syncingExpanders = false;
        UpdateToggleAllLabel();
    }

    private void OnGroupExpanderToggled(object sender, RoutedEventArgs e)
    {
        if (_syncingExpanders || sender is not Expander exp || exp.DataContext is not CollectionViewGroup grp) return;
        if (!string.IsNullOrWhiteSpace(_vm.SearchQuery)) return; // Don't overwrite collapsed preferences while searching

        string name = grp.Name?.ToString() ?? string.Empty;
        if (exp.IsExpanded) _collapsedGroups.Remove(name);
        else _collapsedGroups.Add(name);
        UpdateToggleAllLabel();
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        bool searching = !string.IsNullOrWhiteSpace(ExerciseSearchBox.Text);
        _syncingExpanders = true;
        foreach (var exp in FindVisualChildren<Expander>(ExerciseListBox))
        {
            if (exp.DataContext is CollectionViewGroup grp)
            {
                string name = grp.Name?.ToString() ?? string.Empty;
                exp.IsExpanded = searching || !_collapsedGroups.Contains(name);
            }
        }
        _syncingExpanders = false;
        UpdateToggleAllLabel();
    }

    private void OnToggleAllGroupsClick(object sender, RoutedEventArgs e)
    {
        var expanders = FindVisualChildren<Expander>(ExerciseListBox).ToList();
        if (expanders.Count == 0) return;

        bool anyExpanded = expanders.Any(x => x.IsExpanded);
        bool targetExpanded = !anyExpanded;

        _syncingExpanders = true;
        foreach (var exp in expanders)
        {
            exp.IsExpanded = targetExpanded;
            if (exp.DataContext is CollectionViewGroup grp)
            {
                string name = grp.Name?.ToString() ?? string.Empty;
                if (targetExpanded) _collapsedGroups.Remove(name);
                else _collapsedGroups.Add(name);
            }
        }
        _syncingExpanders = false;
        UpdateToggleAllLabel();
    }

    private void UpdateToggleAllLabel()
    {
        var expanders = FindVisualChildren<Expander>(ExerciseListBox).ToList();
        bool anyExpanded = expanders.Count == 0 || expanders.Any(x => x.IsExpanded);
        ToggleAllGroupsBtn.Content = anyExpanded ? "Collapse All" : "Expand All";
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
                yield return match;
            foreach (var nested in FindVisualChildren<T>(child))
                yield return nested;
        }
    }

    private void OnDeleteSetClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: SetRowViewModel row }) return;

        if (ThemedMessageDialog.Confirm(
            this,
            $"Delete set ({row.DateText}, {row.Reps} reps @ {row.WeightDisplay:0.#} {_vm.UnitLabel})?",
            "Confirm Delete Set",
            "Delete"))
        {
            _vm.DeleteSetCommand.Execute(row);
        }
    }

    private void OnDeleteExerciseClick(object sender, RoutedEventArgs e)
    {
        var selected = _vm.GetSelectedExercises();
        if (selected.Count == 0 && _vm.SelectedExercise == null) return;

        string prompt = selected.Count > 1
            ? $"Delete {selected.Count} selected exercises and all of their logged sets?"
            : $"Delete '{(selected.Count == 1 ? selected[0].Name : _vm.SelectedExercise!.Name)}' and all of its logged sets?";

        if (ThemedMessageDialog.Confirm(this, prompt, "Confirm Delete", "Delete"))
            _vm.DeleteSelectedExercises();
    }

    private void OnDeleteAllExercisesClick(object sender, RoutedEventArgs e)
    {
        if (_vm.TotalExerciseCount == 0) return;

        if (ThemedMessageDialog.Confirm(
            this,
            $"Delete ALL {_vm.TotalExerciseCount} exercises and all logged sets? This cannot be undone.",
            "Confirm Delete All",
            "Delete All"))
        {
            _vm.DeleteAllExercises();
        }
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
            ThemedMessageDialog.ShowError(this, $"Could not import CSV:\n{ex.Message}", "Import Error");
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
            ThemedMessageDialog.ShowError(this, $"Could not export CSV:\n{ex.Message}", "Export Error");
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
            var previousTooltipVis = PointTooltip.Visibility;
            var previousCrosshair = CrosshairVisual.Content;
            PointTooltip.Visibility = Visibility.Collapsed;
            CrosshairVisual.Content = null;

            var dpi = VisualTreeHelper.GetDpi(this);
            int logicalW = Math.Max(1, (int)Math.Round(Viewport.ActualWidth));
            int logicalH = Math.Max(1, (int)Math.Round(Viewport.ActualHeight));
            int pixelW = Math.Max(1, (int)Math.Round(logicalW * dpi.DpiScaleX));
            int pixelH = Math.Max(1, (int)Math.Round(logicalH * dpi.DpiScaleY));

            var rtb = new RenderTargetBitmap(pixelW, pixelH, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);

            // Paint matching light/dark background behind the transparent viewport snapshot at native display DPI
            var bgColor = _vm.IsDarkMode ? Color.FromRgb(26, 31, 39) : Color.FromRgb(243, 246, 250);
            var visual = new DrawingVisual();
            using (var ctx = visual.RenderOpen())
            {
                ctx.DrawRectangle(new SolidColorBrush(bgColor), null, new Rect(0, 0, logicalW, logicalH));
                ctx.DrawRectangle(new VisualBrush(Viewport), null, new Rect(0, 0, logicalW, logicalH));
            }
            rtb.Render(visual);

            PointTooltip.Visibility = previousTooltipVis;
            CrosshairVisual.Content = previousCrosshair;

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(dlg.FileName);
            encoder.Save(fs);
            _vm.ShowStatus($"Saved 3D snapshot to {Path.GetFileName(dlg.FileName)}");
        }
        catch (Exception ex)
        {
            ThemedMessageDialog.ShowError(this, $"Could not save PNG:\n{ex.Message}", "Export Error");
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Replace(' ', '_');
    }
}
