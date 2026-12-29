using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IronSurface.App.Rendering;
using IronSurface.Core.Analytics;
using IronSurface.Core.Models;
using IronSurface.Core.Surface;
using IronSurface.Data;

namespace IronSurface.App.ViewModels;

public sealed record RepPrDisplayRow(int Reps, string BestWeightText, string DateText);

public sealed partial class MainViewModel : ObservableObject
{
    private readonly GymDatabase _db;
    private readonly ExerciseRepository _repo;
    private List<ExerciseSummary> _allSummaries = [];
    private List<ExerciseSet> _currentSets = [];
    private CancellationTokenSource? _rebuildCts;
    private bool _suppressRebuild;

    public event Action<BuiltScene, SurfaceResult>? SceneUpdated;
    public event Action<CameraPreset>? CameraPresetRequested;
    public event Action? ExportPngRequested;
    public event Action<string, string>? StatusNotification;

    public ObservableCollection<ExerciseItemViewModel> FilteredExercises { get; } = [];
    public ObservableCollection<SetRowViewModel> HistoryRows { get; } = [];
    public ObservableCollection<RepPrDisplayRow> RepPrRows { get; } = [];
    public ObservableCollection<int?> AvailableRepSlices { get; } = [];

    public IReadOnlyList<WeightUnit> WeightUnits { get; } = Enum.GetValues<WeightUnit>();
    public IReadOnlyList<ColormapType> Colormaps { get; } = Enum.GetValues<ColormapType>();
    public IReadOnlyList<ExtrapolationMode> ExtrapolationModes { get; } = Enum.GetValues<ExtrapolationMode>();
    public IReadOnlyList<SurfaceAggregation> AggregationModes { get; } = Enum.GetValues<SurfaceAggregation>();
    public IReadOnlyList<DateRangeFilter> DateRanges { get; } = Enum.GetValues<DateRangeFilter>();

    [ObservableProperty] private string _searchQuery = string.Empty;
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
    [ObservableProperty] private bool _includeWarmups = false;
    [ObservableProperty] private int? _highlightRepCount;

    // Quick Log Fields
    [ObservableProperty] private DateTime _logDate = DateTime.Today;
    [ObservableProperty] private string _logWeightText = "135";
    [ObservableProperty] private string _logRepsText = "5";
    [ObservableProperty] private string _logSetCountText = "1";
    [ObservableProperty] private string _logRpeText = string.Empty;
    [ObservableProperty] private bool _logIsWarmup = false;
    [ObservableProperty] private string _logNotes = string.Empty;

    // Stats Display
    [ObservableProperty] private string _bestWeightText = "—";
    [ObservableProperty] private string _bestE1rmText = "—";
    [ObservableProperty] private string _totalVolumeText = "—";
    [ObservableProperty] private string _sessionsCountText = "0";
    [ObservableProperty] private string _workingSetsCountText = "0";
    [ObservableProperty] private string _trendText = "—";
    [ObservableProperty] private string _surfaceModeBadge = "No Data";
    [ObservableProperty] private string _legendMinText = "0";
    [ObservableProperty] private string _legendMaxText = "—";
    [ObservableProperty] private Brush _legendBrush = Colormap.CreateLegendBrush(ColormapType.Viridis);
    [ObservableProperty] private string _statusText = "Ready";
    [ObservableProperty] private bool _isEmptyState = true;
    [ObservableProperty] private string _emptyOverlayMessage = "Click '+ New' to add an exercise, or 'Import CSV' to load your workout log.";

    public string UnitLabel => WeightConverter.UnitLabel(SelectedUnit);

    public MainViewModel(GymDatabase db, ExerciseRepository repo)
    {
        _db = db;
        _repo = repo;

        LoadInitialState();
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
        IncludeWarmups = s.IncludeWarmups;
        Smoothing = s.Smoothing;
        LegendBrush = Colormap.CreateLegendBrush(SelectedColormap);
        _suppressRebuild = false;

        RefreshExerciseList(s.LastExerciseId);
    }

    public void SaveSettings()
    {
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
            IncludeWarmups = IncludeWarmups,
            Smoothing = Smoothing,
            LastExerciseId = SelectedExercise?.Id
        });
    }

    public void RefreshExerciseList(int? selectExerciseId = null)
    {
        _allSummaries = _repo.GetExerciseSummaries();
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

        FilteredExercises.Clear();
        foreach (var summary in matching)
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

    partial void OnSelectedExerciseChanged(ExerciseItemViewModel? value)
    {
        LoadSelectedExerciseSets();
        if (value != null && !_suppressRebuild)
            SaveSettings();
    }

    partial void OnSelectedUnitChanged(WeightUnit value)
    {
        OnPropertyChanged(nameof(UnitLabel));
        if (_suppressRebuild) return;
        RefreshExerciseList(SelectedExercise?.Id);
        RefreshHistoryRows();
        UpdateStatsDisplay();
        ScheduleSurfaceRebuild();
        SaveSettings();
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
    partial void OnSmoothingChanged(double value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(debounceMs: 45); SaveSettings(); } }
    partial void OnShowPointsChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnShowWireframeChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnShowContoursChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnShowDropLinesChanged(bool value) { if (!_suppressRebuild) { ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnIncludeWarmupsChanged(bool value) { if (!_suppressRebuild) { UpdateStatsDisplay(); ScheduleSurfaceRebuild(); SaveSettings(); } }
    partial void OnHighlightRepCountChanged(int? value) { if (!_suppressRebuild) ScheduleSurfaceRebuild(); }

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

        // Pre-fill quick log from the most recent working set
        var last = _currentSets.FirstOrDefault(s => !s.IsWarmup) ?? _currentSets.FirstOrDefault();
        if (last != null)
        {
            LogWeightText = WeightConverter.ToDisplay(last.WeightKg, SelectedUnit).ToString("0.#");
            LogRepsText = last.Reps.ToString();
        }

        // Populate available rep slices for the iso-rep curve highlight
        var prevHighlight = HighlightRepCount;
        AvailableRepSlices.Clear();
        AvailableRepSlices.Add(null);
        foreach (var r in _currentSets.Where(s => s.Reps > 0).Select(s => s.Reps).Distinct().OrderBy(x => x))
            AvailableRepSlices.Add(r);

        if (prevHighlight.HasValue && AvailableRepSlices.Contains(prevHighlight.Value))
            HighlightRepCount = prevHighlight;
        else
            HighlightRepCount = null;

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
        UpdateStatsDisplay();
        RefreshSidebarCountsOnly();
        ScheduleSurfaceRebuild(debounceMs: 60);
        StatusText = $"Updated set ({updated.PerformedAt:yyyy-MM-dd}, {updated.Reps} reps)";
    }

    private void RefreshSidebarCountsOnly()
    {
        if (SelectedExercise == null) return;
        int id = SelectedExercise.Id;
        _allSummaries = _repo.GetExerciseSummaries();
        var updatedSummary = _allSummaries.FirstOrDefault(s => s.Exercise.Id == id);
        if (updatedSummary != null)
        {
            int idx = FilteredExercises.IndexOf(SelectedExercise);
            if (idx >= 0)
            {
                _suppressRebuild = true;
                var replacement = new ExerciseItemViewModel(updatedSummary, SelectedUnit);
                FilteredExercises[idx] = replacement;
                SelectedExercise = replacement;
                _suppressRebuild = false;
            }
        }
    }

    private void UpdateStatsDisplay()
    {
        var stats = ExerciseStatsCalculator.Calculate(_currentSets, IncludeWarmups);
        string u = UnitLabel;

        if (stats.TotalWorkingSets == 0)
        {
            BestWeightText = "—";
            BestE1rmText = "—";
            TotalVolumeText = "—";
            SessionsCountText = "0";
            WorkingSetsCountText = "0";
            TrendText = "—";
            RepPrRows.Clear();
            return;
        }

        BestWeightText = $"{WeightConverter.ToDisplay(stats.BestWeightKg, SelectedUnit):0.#} {u}";
        BestE1rmText = $"{WeightConverter.ToDisplay(stats.BestE1rmKg, SelectedUnit):0.#} {u}";
        double vol = WeightConverter.ToDisplay(stats.TotalVolumeKg, SelectedUnit);
        TotalVolumeText = vol >= 10000 ? $"{vol / 1000.0:0.1}k {u}" : $"{vol:0} {u}";
        SessionsCountText = stats.TotalSessions.ToString();
        WorkingSetsCountText = stats.TotalWorkingSets.ToString();

        double trendDisplay = WeightConverter.ToDisplay(stats.E1rmTrendKgPerMonth, SelectedUnit);
        string sign = trendDisplay >= 0 ? "+" : "";
        TrendText = stats.TotalSessions >= 2 ? $"{sign}{trendDisplay:0.1} {u}/mo" : "—";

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
            IncludeWarmups = IncludeWarmups,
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
            ShowDropLines: ShowDropLines);

        Task.Run(async () =>
        {
            if (debounceMs > 0)
                await Task.Delay(debounceMs, token).ConfigureAwait(false);
            if (token.IsCancellationRequested) return;

            var surfaceResult = SurfaceBuilder.Build(setsSnapshot, surfOpts);
            if (token.IsCancellationRequested) return;

            Application.Current.Dispatcher.Invoke(() =>
            {
                if (token.IsCancellationRequested) return;
                var scene = SurfaceSceneBuilder.Build(surfaceResult, renderOpts);
                ApplySurfaceMetadata(surfaceResult);
                SceneUpdated?.Invoke(scene, surfaceResult);
            });
        }, token);
    }

    private void ApplySurfaceMetadata(SurfaceResult result)
    {
        IsEmptyState = result.Mode == SurfaceMode.Empty;
        if (SelectedExercise == null)
            EmptyOverlayMessage = "Click '+ New' to add an exercise, or 'Import CSV' to load your workout log.";
        else if (IsEmptyState)
            EmptyOverlayMessage = $"No logged sets for {SelectedExercise.Name} in this range yet. Use Quick Log on the right!";

        SurfaceModeBadge = result.Mode switch
        {
            SurfaceMode.Empty => "No Data",
            SurfaceMode.PointsOnly => "Single Point",
            SurfaceMode.Line => "2-Point Line",
            SurfaceMode.Ribbon => "3D Ribbon (1 axis constant)",
            SurfaceMode.Surface => $"Smooth TPS Surface ({result.DataPoints.Count} pts)",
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

    [RelayCommand]
    private void LogSet()
    {
        if (SelectedExercise == null)
        {
            StatusNotification?.Invoke("No Exercise Selected", "Please create or select an exercise first.");
            return;
        }

        if (!double.TryParse(LogWeightText, out double weightVal) || weightVal < 0)
        {
            StatusNotification?.Invoke("Invalid Weight", "Enter a non-negative number for weight (use 0 for bodyweight).");
            return;
        }
        if (!int.TryParse(LogRepsText, out int reps) || reps <= 0)
        {
            StatusNotification?.Invoke("Invalid Reps", "Enter a positive whole number for reps.");
            return;
        }
        if (!int.TryParse(LogSetCountText, out int setCount) || setCount <= 0 || setCount > 50)
        {
            setCount = 1;
        }

        double? rpe = null;
        if (!string.IsNullOrWhiteSpace(LogRpeText))
        {
            if (double.TryParse(LogRpeText, out double parsedRpe) && parsedRpe is >= 1 and <= 10)
                rpe = parsedRpe;
            else
            {
                StatusNotification?.Invoke("Invalid RPE", "RPE must be between 1 and 10.");
                return;
            }
        }

        double weightKg = WeightConverter.ToKg(weightVal, SelectedUnit);
        var date = DateOnly.FromDateTime(LogDate);
        var notes = LogNotes.Trim();

        var batch = Enumerable.Range(0, setCount).Select(_ => new ExerciseSet
        {
            ExerciseId = SelectedExercise.Id,
            PerformedAt = date,
            Reps = reps,
            WeightKg = weightKg,
            Rpe = rpe,
            IsWarmup = LogIsWarmup,
            Notes = notes
        }).ToList();

        _repo.AddSetsBatch(batch);
        LogNotes = string.Empty;
        LogSetCountText = "1";
        LoadSelectedExerciseSets();
        RefreshSidebarCountsOnly();
        StatusText = $"Logged {setCount}×{reps} @ {weightVal:0.#} {UnitLabel} on {date:MMM d, yyyy}";
    }

    [RelayCommand]
    private void RepeatLastSet()
    {
        var last = _currentSets.FirstOrDefault(s => !s.IsWarmup) ?? _currentSets.FirstOrDefault();
        if (last == null) return;
        LogDate = DateTime.Today;
        LogWeightText = WeightConverter.ToDisplay(last.WeightKg, SelectedUnit).ToString("0.#");
        LogRepsText = last.Reps.ToString();
        LogRpeText = last.Rpe?.ToString("0.#") ?? string.Empty;
        LogIsWarmup = last.IsWarmup;
    }

    [RelayCommand]
    private void DeleteSet(SetRowViewModel? row)
    {
        if (row == null) return;
        _repo.DeleteSet(row.Id);
        LoadSelectedExerciseSets();
        RefreshSidebarCountsOnly();
        StatusText = $"Deleted set ({row.DateText}, {row.Reps} reps)";
    }

    public void AddExercise(string name, string muscleGroup, string equipment, string notes)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var existing = _repo.GetExerciseByName(name);
        if (existing != null)
        {
            RefreshExerciseList(existing.Id);
            StatusText = $"Selected existing exercise '{existing.Name}'";
            return;
        }

        int id = _repo.AddExercise(new Exercise
        {
            Name = name.Trim(),
            MuscleGroup = string.IsNullOrWhiteSpace(muscleGroup) ? "Other" : muscleGroup.Trim(),
            Equipment = string.IsNullOrWhiteSpace(equipment) ? "Barbell" : equipment.Trim(),
            Notes = notes.Trim()
        });
        RefreshExerciseList(id);
        StatusText = $"Added exercise '{name.Trim()}'";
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
        StatusText = toDelete.Count == 1
            ? $"Deleted exercise '{toDelete[0].Name}'"
            : $"Deleted {toDelete.Count} exercises.";
    }

    public void DeleteAllExercises()
    {
        int count = _repo.DeleteAllExercises();
        RefreshExerciseList();
        StatusText = count > 0
            ? $"Deleted all {count} exercises."
            : "No exercises to delete.";
    }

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
        StatusText = $"Imported {result.SetsImported} sets ({result.ExercisesCreated} new exercises, {result.RowsSkipped} skipped).";
    }

    public void ExportCsv(string filePath)
    {
        var data = _repo.GetExerciseSummaries()
            .Select(s => (s.Exercise, (IEnumerable<ExerciseSet>)_repo.GetSetsForExercise(s.Exercise.Id)));
        CsvInterop.ExportToCsv(filePath, data, SelectedUnit);
        StatusText = $"Exported CSV backup to {System.IO.Path.GetFileName(filePath)}";
    }
}
