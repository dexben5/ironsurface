using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IronSurface.App.Rendering;
using IronSurface.Core.Analytics;
using IronSurface.Core.Models;
using IronSurface.Core.Surface;
using IronSurface.Data;

namespace IronSurface.App.ViewModels;

public sealed record RepPrDisplayRow(int Reps, string BestWeightText, string DateText);

public enum ExerciseSortMode
{
    Name,
    MostRecent,
    MostSets,
    HeaviestPr
}

public sealed record ExerciseSortOption(ExerciseSortMode Mode, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly GymDatabase _db;
    private readonly ExerciseRepository _repo;
    private List<ExerciseSummary> _allSummaries = [];
    private List<ExerciseSet> _currentSets = [];
    private CancellationTokenSource? _rebuildCts;
    private readonly DispatcherTimer _statusResetTimer;
    private readonly DispatcherTimer _settingsSaveTimer;
    private bool _settingsDirty;
    private string _ambientStatusText = "No workouts logged yet";
    private bool _suppressRebuild;
    private bool _suppressSelectionReload;

    public event Action<BuiltScene, SurfaceResult>? SceneUpdated;
    public event Action<CameraPreset>? CameraPresetRequested;
    public event Action? ExportPngRequested;

    public ObservableCollection<ExerciseItemViewModel> FilteredExercises { get; } = [];
    public ICollectionView GroupedExercises { get; }
    public ObservableCollection<SetRowViewModel> HistoryRows { get; } = [];
    public ObservableCollection<RepPrDisplayRow> RepPrRows { get; } = [];
    public ObservableCollection<int?> AvailableRepSlices { get; } = [];

    public IReadOnlyList<ExerciseSortOption> SortOptions { get; } =
    [
        new(ExerciseSortMode.Name, "A–Z"),
        new(ExerciseSortMode.MostRecent, "Most Recent"),
        new(ExerciseSortMode.MostSets, "Most Sets"),
        new(ExerciseSortMode.HeaviestPr, "Heaviest PR")
    ];

    public IReadOnlyList<WeightUnit> WeightUnits { get; } = Enum.GetValues<WeightUnit>();
    public IReadOnlyList<ColormapType> Colormaps { get; } = Enum.GetValues<ColormapType>();
    public IReadOnlyList<ExtrapolationMode> ExtrapolationModes { get; } = Enum.GetValues<ExtrapolationMode>();
    public IReadOnlyList<SurfaceAggregation> AggregationModes { get; } = Enum.GetValues<SurfaceAggregation>();
    public IReadOnlyList<DateRangeFilter> DateRanges { get; } = Enum.GetValues<DateRangeFilter>();

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private ExerciseSortOption _selectedSortOption;
    [ObservableProperty] private ExerciseItemViewModel? _selectedExercise;
    [ObservableProperty] private int _selectedExerciseCount;
    [ObservableProperty] private string _deleteSelectedButtonText = "Delete Selected";
    [ObservableProperty] private bool _hasSelectedExercises;
    [ObservableProperty] private bool _hasAnyExercises;
    [ObservableProperty] private WeightUnit _selectedUnit = WeightUnit.Lb;
    [ObservableProperty] private ColormapType _selectedColormap = ColormapType.Viridis;
    [ObservableProperty] private ExtrapolationMode _selectedExtrapolation = ExtrapolationMode.ConfidenceFade;
    [ObservableProperty] private SurfaceAggregation _selectedAggregation = SurfaceAggregation.MaxWeight;
    [ObservableProperty] private DateRangeFilter _selectedDateRange = DateRangeFilter.All;

    [ObservableProperty] private double _smoothing = 0.25;
    [ObservableProperty] private bool _showPoints = true;
    [ObservableProperty] private bool _showWireframe = false;
    [ObservableProperty] private bool _showContours = true;
    [ObservableProperty] private bool _showDropLines = true;
    [ObservableProperty] private bool _showCrosshair = true;
    [ObservableProperty] private bool _isDarkMode = false;
    [ObservableProperty] private int? _highlightRepCount;

    // Stats Display (pure formula-free metrics)
    [ObservableProperty] private string _bestWeightText = "—";
    [ObservableProperty] private string _bestWeightSubText = string.Empty;
    [ObservableProperty] private string _totalVolumeText = "—";
    [ObservableProperty] private string _sessionsCountText = "0";
    [ObservableProperty] private string _totalSetsCountText = "0";
    [ObservableProperty] private string _surfaceModeBadge = "No Data";
    [ObservableProperty] private string _legendMinText = "0";
    [ObservableProperty] private string _legendMaxText = "—";
    [ObservableProperty] private Brush _legendBrush = Colormap.CreateLegendBrush(ColormapType.Viridis);
    [ObservableProperty] private string _statusText = "No workouts logged yet";
    [ObservableProperty] private bool _isEmptyState = true;
    [ObservableProperty] private string _emptyOverlayMessage = "Use File → Import CSV (Ctrl+I) or New Exercise (Ctrl+N) to get started.";

    public string UnitLabel => WeightConverter.UnitLabel(SelectedUnit);
    public bool IsUnitLb => SelectedUnit == WeightUnit.Lb;
    public bool IsUnitKg => SelectedUnit == WeightUnit.Kg;

    public MainViewModel(GymDatabase db, ExerciseRepository repo)
    {
        _db = db;
        _repo = repo;
        _selectedSortOption = SortOptions[0];

        GroupedExercises = CollectionViewSource.GetDefaultView(FilteredExercises);
        GroupedExercises.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ExerciseItemViewModel.MuscleGroup)));

        _statusResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _statusResetTimer.Tick += (_, _) =>
        {
            _statusResetTimer.Stop();
            StatusText = _ambientStatusText;
        };

        _settingsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _settingsSaveTimer.Tick += (_, _) =>
        {
            _settingsSaveTimer.Stop();
            if (_settingsDirty)
                SaveSettings();
        };

        LoadInitialState();
    }

    public void RefreshAmbientStatus(bool updateIfIdle = true)
    {
        var summary = _repo.GetDatasetSummary();
        if (summary.ExerciseCount == 0)
        {
            _ambientStatusText = "No workouts logged yet";
        }
        else if (summary.TotalSets == 0 || !summary.FirstDate.HasValue || !summary.LastDate.HasValue)
        {
            string exWord = summary.ExerciseCount == 1 ? "exercise" : "exercises";
            _ambientStatusText = $"{summary.ExerciseCount} {exWord} · No sets logged yet";
        }
        else
        {
            string exWord = summary.ExerciseCount == 1 ? "exercise" : "exercises";
            string setWord = summary.TotalSets == 1 ? "set" : "sets";
            string range = summary.FirstDate.Value.Year == summary.LastDate.Value.Year && summary.FirstDate.Value.Month == summary.LastDate.Value.Month
                ? summary.FirstDate.Value.ToString("MMM yyyy")
                : $"{summary.FirstDate.Value:MMM yyyy} – {summary.LastDate.Value:MMM yyyy}";
            _ambientStatusText = $"{summary.ExerciseCount} {exWord} · {summary.TotalSets:N0} {setWord} · {range}";
        }

        if (updateIfIdle && !_statusResetTimer.IsEnabled)
            StatusText = _ambientStatusText;
    }

    public void ShowStatus(string message)
    {
        RefreshAmbientStatus(updateIfIdle: false);
        StatusText = message;
        _statusResetTimer.Stop();
        _statusResetTimer.Start();
    }

    private void LoadInitialState()
    {
        _suppressRebuild = true;
        var s = _repo.LoadSettings();
        SelectedUnit = s.PreferredUnit;
        SelectedColormap = s.Colormap;
        SelectedExtrapolation = s.Extrapolation;
        SelectedAggregation = s.Aggregation;
        ShowPoints = s.ShowPoints;
        ShowWireframe = s.ShowWireframe;
        ShowContours = s.ShowContours;
        ShowDropLines = s.ShowDropLines;
        ShowCrosshair = s.ShowCrosshair;
        Smoothing = s.Smoothing;
        IsDarkMode = s.IsDarkMode;
        LegendBrush = Colormap.CreateLegendBrush(SelectedColormap);
        _suppressRebuild = false;

        RefreshExerciseList(s.LastExerciseId);
    }

    private void ScheduleSaveSettings()
    {
        _settingsDirty = true;
        _settingsSaveTimer.Stop();
        _settingsSaveTimer.Start();
    }

    public void SaveSettings()
    {
        _settingsSaveTimer.Stop();
        _settingsDirty = false;
        _repo.SaveSettings(new AppSettings
        {
            PreferredUnit = SelectedUnit,
            Colormap = SelectedColormap,
            Extrapolation = SelectedExtrapolation,
            Aggregation = SelectedAggregation,
            ShowPoints = ShowPoints,
            ShowWireframe = ShowWireframe,
            ShowContours = ShowContours,
            ShowDropLines = ShowDropLines,
            ShowCrosshair = ShowCrosshair,
            Smoothing = Smoothing,
            LastExerciseId = SelectedExercise?.Id,
            IsDarkMode = IsDarkMode
        });
    }

    public void RefreshExerciseList(int? selectExerciseId = null)
    {
        _allSummaries = _repo.GetExerciseSummaries();
        RefreshAmbientStatus();
        ApplySearchFilter(selectExerciseId ?? SelectedExercise?.Id);
    }

    private void ApplySearchFilter(int? selectId = null)
    {
        string q = SearchQuery.Trim();
        var matching = string.IsNullOrEmpty(q)
            ? _allSummaries
            : _allSummaries.Where(s =>
                s.Exercise.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Exercise.MuscleGroup.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        // Always group alphabetically by category, then apply user's chosen sort inside each category
        var mode = SelectedSortOption?.Mode ?? ExerciseSortMode.Name;
        IOrderedEnumerable<ExerciseSummary> ordered = matching
            .OrderBy(s => s.Exercise.MuscleGroup, StringComparer.OrdinalIgnoreCase);

        ordered = mode switch
        {
            ExerciseSortMode.MostRecent => ordered
                .ThenByDescending(s => s.LastPerformed ?? DateOnly.MinValue)
                .ThenBy(s => s.Exercise.Name, StringComparer.OrdinalIgnoreCase),
            ExerciseSortMode.MostSets => ordered
                .ThenByDescending(s => s.WorkingSetCount)
                .ThenBy(s => s.Exercise.Name, StringComparer.OrdinalIgnoreCase),
            ExerciseSortMode.HeaviestPr => ordered
                .ThenByDescending(s => s.BestWeightKg)
                .ThenBy(s => s.Exercise.Name, StringComparer.OrdinalIgnoreCase),
            _ => ordered.ThenBy(s => s.Exercise.Name, StringComparer.OrdinalIgnoreCase)
        };

        FilteredExercises.Clear();
        foreach (var summary in ordered)
            FilteredExercises.Add(new ExerciseItemViewModel(summary, SelectedUnit));

        HasAnyExercises = _allSummaries.Count > 0;

        ExerciseItemViewModel? toSelect = null;
        if (selectId.HasValue)
            toSelect = FilteredExercises.FirstOrDefault(e => e.Id == selectId.Value);
        toSelect ??= FilteredExercises.FirstOrDefault();

        if (!ReferenceEquals(SelectedExercise, toSelect))
            SelectedExercise = toSelect;
        else if (toSelect == null)
            LoadSelectedExerciseSets();

        UpdateSelectionState(toSelect != null ? [toSelect] : []);
    }

    partial void OnSearchQueryChanged(string value) => ApplySearchFilter();

    partial void OnSelectedSortOptionChanged(ExerciseSortOption value)
    {
        if (!_suppressRebuild)
            ApplySearchFilter(SelectedExercise?.Id);
    }

    partial void OnSelectedExerciseChanged(ExerciseItemViewModel? value)
    {
        if (_suppressSelectionReload) return;
        LoadSelectedExerciseSets();
        if (value != null && !_suppressRebuild)
            SaveSettings();
    }

    partial void OnSelectedUnitChanged(WeightUnit value)
    {
        OnPropertyChanged(nameof(UnitLabel));
        OnPropertyChanged(nameof(IsUnitLb));
        OnPropertyChanged(nameof(IsUnitKg));
        if (_suppressRebuild) return;

        // Defer refresh so the menu popup closes immediately with zero UI hang,
        // and skip redundant SQLite re-query since _currentSets and _allSummaries are already in memory.
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _suppressSelectionReload = true;
            ApplySearchFilter(SelectedExercise?.Id);
            _suppressSelectionReload = false;

            RefreshHistoryRows();
            UpdateStatsDisplay();
            ScheduleSurfaceRebuild();
            SaveSettings();
        });
    }

    partial void OnSelectedColormapChanged(ColormapType value)
    {
        LegendBrush = Colormap.CreateLegendBrush(value);
        if (_suppressRebuild) return;
        ScheduleSurfaceRebuild();
        SaveSettings();
    }

    partial void OnSelectedExtrapolationChanged(ExtrapolationMode value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnSelectedAggregationChanged(SurfaceAggregation value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnSelectedDateRangeChanged(DateRangeFilter value) { if (!_suppressRebuild) ScheduleSurfaceRebuild(); }
    partial void OnSmoothingChanged(double value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(debounceMs: 45); ScheduleSaveSettings(); } }
    partial void OnShowPointsChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnShowWireframeChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnShowContoursChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnShowDropLinesChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnShowCrosshairChanged(bool value)
    {
        if (!_suppressRebuild)
            SaveSettings();
    }
    partial void OnIsDarkModeChanged(bool value)
    {
        if (_suppressRebuild) return;
        App.ApplyTheme(value);
        ScheduleSurfaceRebuild();
        SaveSettings();
    }
    partial void OnHighlightRepCountChanged(int? value) { if (!_suppressRebuild) ScheduleSurfaceRebuild(); }

    private void RefreshAvailableRepSlices()
    {
        var prevHighlight = HighlightRepCount;
        AvailableRepSlices.Clear();
        AvailableRepSlices.Add(null);
        foreach (var r in _currentSets.Where(s => s.Reps > 0).Select(s => s.Reps).Distinct().OrderBy(x => x))
            AvailableRepSlices.Add(r);

        if (prevHighlight.HasValue && AvailableRepSlices.Contains(prevHighlight.Value))
            HighlightRepCount = prevHighlight;
        else
            HighlightRepCount = null;
    }

    private void LoadSelectedExerciseSets()
    {
        if (SelectedExercise == null)
        {
            _currentSets = [];
            HistoryRows.Clear();
            AvailableRepSlices.Clear();
            UpdateStatsDisplay();
            ScheduleSurfaceRebuild();
            return;
        }

        _currentSets = _repo.GetSetsForExercise(SelectedExercise.Id);
        RefreshAvailableRepSlices();

        RefreshHistoryRows();
        UpdateStatsDisplay();
        ScheduleSurfaceRebuild();
    }

    private void RefreshHistoryRows()
    {
        HistoryRows.Clear();
        foreach (var s in _currentSets)
        {
            HistoryRows.Add(new SetRowViewModel(s, SelectedUnit, OnSetRowEdited));
        }
    }

    private void OnSetRowEdited(ExerciseSet updated)
    {
        _repo.UpdateSet(updated);
        RefreshAvailableRepSlices();
        UpdateStatsDisplay();
        RefreshSidebarCountsOnly();
        RefreshAmbientStatus();
        ScheduleSurfaceRebuild(debounceMs: 60);
        ShowStatus($"Updated set ({updated.PerformedAt:yyyy-MM-dd}, {updated.Reps} reps)");
    }

    private void RefreshSidebarCountsOnly()
    {
        if (SelectedExercise == null) return;
        int id = SelectedExercise.Id;
        _allSummaries = _repo.GetExerciseSummaries();
        var updatedSummary = _allSummaries.FirstOrDefault(s => s.Exercise.Id == id);
        if (updatedSummary != null)
        {
            // Update in place so ListBox selection and scroll position stay intact
            SelectedExercise.UpdateFrom(updatedSummary, SelectedUnit);
        }
    }

    private void UpdateStatsDisplay()
    {
        var stats = ExerciseStatsCalculator.Calculate(_currentSets);
        string u = UnitLabel;

        if (stats.TotalSets == 0)
        {
            BestWeightText = "—";
            BestWeightSubText = string.Empty;
            TotalVolumeText = "—";
            SessionsCountText = "0";
            TotalSetsCountText = "0";
            RepPrRows.Clear();
            return;
        }

        BestWeightText = $"{WeightConverter.ToDisplay(stats.BestWeightKg, SelectedUnit):0.#} {u}";
        BestWeightSubText = stats.BestWeightSet != null
            ? $"× {stats.BestWeightSet.Reps} {(stats.BestWeightSet.Reps == 1 ? "rep" : "reps")} · {stats.BestWeightSet.PerformedAt:MMM d, yy}"
            : string.Empty;
        double vol = WeightConverter.ToDisplay(stats.TotalVolumeKg, SelectedUnit);
        TotalVolumeText = vol >= 10000 ? $"{vol / 1000.0:0.0}k {u}" : $"{vol:0} {u}";
        SessionsCountText = stats.TotalSessions.ToString();
        TotalSetsCountText = stats.TotalSets.ToString();

        RepPrRows.Clear();
        foreach (var pr in stats.RepRangePrs)
        {
            RepPrRows.Add(new RepPrDisplayRow(
                pr.Reps,
                $"{WeightConverter.ToDisplay(pr.BestWeightKg, SelectedUnit):0.#} {u}",
                pr.AchievedOn.ToString("MMM d, yy")));
        }
    }

    public void ScheduleSurfaceRebuild(int debounceMs = 0)
    {
        _rebuildCts?.Cancel();
        var cts = new CancellationTokenSource();
        _rebuildCts = cts;
        var token = cts.Token;

        var setsSnapshot = _currentSets.ToList();
        var today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly? dateFrom = SelectedDateRange switch
        {
            DateRangeFilter.OneMonth => today.AddMonths(-1),
            DateRangeFilter.ThreeMonths => today.AddMonths(-3),
            DateRangeFilter.SixMonths => today.AddMonths(-6),
            DateRangeFilter.OneYear => today.AddYears(-1),
            _ => null
        };

        var surfOpts = new SurfaceOptions
        {
            Aggregation = SelectedAggregation,
            Smoothing = Smoothing,
            Extrapolation = SelectedExtrapolation,
            DateFrom = dateFrom,
            DisplayUnit = SelectedUnit,
            HighlightRepCount = HighlightRepCount
        };

        var renderOpts = new SurfaceRenderOptions(
            Colormap: SelectedColormap,
            Extrapolation: SelectedExtrapolation,
            DisplayUnit: SelectedUnit,
            ShowPoints: ShowPoints,
            ShowWireframe: ShowWireframe,
            ShowContours: ShowContours,
            ShowDropLines: ShowDropLines,
            IsDarkMode: IsDarkMode);

        _ = Task.Run(async () =>
        {
            try
            {
                if (debounceMs > 0)
                    await Task.Delay(debounceMs, token).ConfigureAwait(false);
                if (token.IsCancellationRequested) return;

                var surfaceResult = SurfaceBuilder.Build(setsSnapshot, surfOpts);
                if (token.IsCancellationRequested) return;

                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                    return;

                await dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    var scene = SurfaceSceneBuilder.Build(surfaceResult, renderOpts);
                    ApplySurfaceMetadata(surfaceResult);
                    SceneUpdated?.Invoke(scene, surfaceResult);
                }, DispatcherPriority.Normal, token);
            }
            catch (OperationCanceledException)
            {
                // Expected when superseded by a newer rebuild request or window close
            }
        }, token);
    }

    private void ApplySurfaceMetadata(SurfaceResult result)
    {
        IsEmptyState = result.Mode == SurfaceMode.Empty;
        if (SelectedExercise == null)
            EmptyOverlayMessage = "Use File → Import CSV (Ctrl+I) or New Exercise (Ctrl+N) to get started.";
        else if (IsEmptyState)
            EmptyOverlayMessage = $"No logged sets for {SelectedExercise.Name} in this range yet. Press Ctrl+L or click Log to add sets.";

        SurfaceModeBadge = result.Mode switch
        {
            SurfaceMode.Empty => "No Data",
            SurfaceMode.PointsOnly => "Single Point",
            SurfaceMode.Line => "2-Point Line",
            SurfaceMode.Ribbon => "3D Ribbon (1 axis constant)",
            SurfaceMode.Surface => $"Smooth Surface ({result.DataPoints.Count} pts)",
            _ => "Ready"
        };

        if (result.Mode == SurfaceMode.Empty)
        {
            LegendMinText = "—";
            LegendMaxText = "—";
        }
        else
        {
            var mapper = new CoordinateMapper(result);
            LegendMinText = $"{mapper.MinWeight:0} {UnitLabel}";
            LegendMaxText = $"{mapper.MaxWeight:0} {UnitLabel}";
        }
    }

    public IReadOnlyList<Exercise> GetAllExercisesOrdered() =>
        _allSummaries
            .Select(s => s.Exercise)
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public ExerciseSet? GetLastSetForExercise(int exerciseId) =>
        _repo.GetSetsForExercise(exerciseId).FirstOrDefault();

    public void AddSets(int exerciseId, DateOnly date, double weightDisplayValue, int reps, int setCount, string notes)
    {
        double weightKg = WeightConverter.ToKg(weightDisplayValue, SelectedUnit);
        var batch = Enumerable.Range(0, Math.Max(1, setCount)).Select(_ => new ExerciseSet
        {
            ExerciseId = exerciseId,
            PerformedAt = date,
            Reps = reps,
            WeightKg = weightKg,
            Notes = notes
        }).ToList();

        _repo.AddSetsBatch(batch);
        RefreshExerciseList(exerciseId);
        ShowStatus($"Logged {batch.Count}×{reps} @ {weightDisplayValue:0.#} {UnitLabel} on {date:MMM d, yyyy}");
    }

    [RelayCommand]
    private void DeleteSet(SetRowViewModel? row)
    {
        if (row == null) return;
        _repo.DeleteSet(row.Id);
        LoadSelectedExerciseSets();
        RefreshSidebarCountsOnly();
        RefreshAmbientStatus();
        ShowStatus($"Deleted set ({row.DateText}, {row.Reps} reps)");
    }

    public void AddExercise(string name, string muscleGroup, string notes)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var existing = _repo.GetExerciseByName(name);
        if (existing != null)
        {
            RefreshExerciseList(existing.Id);
            ShowStatus($"Selected existing exercise '{existing.Name}'");
            return;
        }

        int id = _repo.AddExercise(new Exercise
        {
            Name = name.Trim(),
            MuscleGroup = string.IsNullOrWhiteSpace(muscleGroup) ? "Other" : muscleGroup.Trim(),
            Equipment = string.Empty,
            Notes = notes.Trim()
        });
        RefreshExerciseList(id);
        ShowStatus($"Added exercise '{name.Trim()}'");
    }

    private List<ExerciseItemViewModel> _selectedExercises = [];

    public int TotalExerciseCount => _allSummaries.Count;

    public void UpdateSelectionState(IReadOnlyList<ExerciseItemViewModel> selected)
    {
        _selectedExercises = selected.ToList();
        SelectedExerciseCount = _selectedExercises.Count;
        HasSelectedExercises = SelectedExerciseCount > 0;
        DeleteSelectedButtonText = SelectedExerciseCount > 1
            ? $"Delete Selected ({SelectedExerciseCount})"
            : "Delete Selected";
    }

    public IReadOnlyList<ExerciseItemViewModel> GetSelectedExercises() => _selectedExercises;

    public void DeleteSelectedExercises()
    {
        var toDelete = _selectedExercises.Count > 0
            ? _selectedExercises.ToList()
            : (SelectedExercise != null ? [SelectedExercise] : []);
        if (toDelete.Count == 0) return;

        _repo.DeleteExercises(toDelete.Select(e => e.Id));
        RefreshExerciseList();
        ShowStatus(toDelete.Count == 1
            ? $"Deleted exercise '{toDelete[0].Name}'"
            : $"Deleted {toDelete.Count} exercises.");
    }

    public void DeleteAllExercises()
    {
        int count = _repo.DeleteAllExercises();
        RefreshExerciseList();
        ShowStatus(count > 0
            ? $"Deleted all {count} exercises."
            : "No exercises to delete.");
    }

    [RelayCommand]
    private void SetUnit(string unitName)
    {
        if (Enum.TryParse<WeightUnit>(unitName, out var unit))
            SelectedUnit = unit;
    }

    [RelayCommand]
    private void ToggleDarkMode() => IsDarkMode = !IsDarkMode;

    [RelayCommand]
    private void SetCameraPreset(string presetName)
    {
        if (Enum.TryParse<CameraPreset>(presetName, out var preset))
            CameraPresetRequested?.Invoke(preset);
    }

    [RelayCommand]
    private void ExportPng() => ExportPngRequested?.Invoke();

    public void ImportCsv(string filePath)
    {
        var result = CsvInterop.ImportFromCsv(filePath, _repo, SelectedUnit, SelectedExercise?.Name);
        RefreshExerciseList(SelectedExercise?.Id);
        ShowStatus($"Imported {result.SetsImported} sets ({result.ExercisesCreated} new exercises, {result.RowsSkipped} skipped).");
    }

    public void ExportCsv(string filePath)
    {
        var data = _repo.GetExerciseSummaries()
            .Select(s => (s.Exercise, (IEnumerable<ExerciseSet>)_repo.GetSetsForExercise(s.Exercise.Id)));
        CsvInterop.ExportToCsv(filePath, data, SelectedUnit);
        ShowStatus($"Exported CSV backup to {System.IO.Path.GetFileName(filePath)}");
    }
}
