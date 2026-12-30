using IronSurface.Core.Analytics;
using IronSurface.Core.Models;
using IronSurface.Core.Surface;
using IronSurface.Data;

namespace IronSurface.Core.Tests;

public class DataLayerTests
{
    private static (GymDatabase Db, ExerciseRepository Repo, string Path) CreateTempRepo()
    {
        string path = Path.Combine(System.IO.Path.GetTempPath(), $"ironsurface_test_{Guid.NewGuid():N}.db");
        var db = new GymDatabase(path);
        db.Initialize();
        return (db, new ExerciseRepository(db), path);
    }

    [Fact]
    public void Repository_CrudAndSettings_RoundTrip()
    {
        var (_, repo, path) = CreateTempRepo();
        try
        {
            int exId = repo.AddExercise(new Exercise { Name = "Incline Press", MuscleGroup = "Chest", Equipment = "Dumbbell" });
            Assert.True(exId > 0);

            int setId = repo.AddSet(new ExerciseSet
            {
                ExerciseId = exId,
                PerformedAt = new DateOnly(2026, 4, 10),
                Reps = 8,
                WeightKg = 36.28,
                Notes = "Felt strong"
            });

            var summaries = repo.GetExerciseSummaries();
            Assert.Single(summaries);
            Assert.Equal(1, summaries[0].WorkingSetCount);

            var sets = repo.GetSetsForExercise(exId);
            Assert.Single(sets);
            Assert.Equal(8, sets[0].Reps);

            sets[0].Reps = 10;
            repo.UpdateSet(sets[0]);
            Assert.Equal(10, repo.GetSetsForExercise(exId)[0].Reps);

            var settings = new AppSettings
            {
                PreferredUnit = WeightUnit.Kg,
                Colormap = ColormapType.Plasma,
                Smoothing = 0.42,
                ShowContours = false,
                ShowCrosshair = false,
                LastExerciseId = exId,
                IsDarkMode = true
            };
            repo.SaveSettings(settings);
            var loaded = repo.LoadSettings();
            Assert.Equal(WeightUnit.Kg, loaded.PreferredUnit);
            Assert.Equal(ColormapType.Plasma, loaded.Colormap);
            Assert.Equal(0.42, loaded.Smoothing, 3);
            Assert.False(loaded.ShowContours);
            Assert.False(loaded.ShowCrosshair);
            Assert.Equal(exId, loaded.LastExerciseId);
            Assert.True(loaded.IsDarkMode);

            repo.DeleteSet(setId);
            Assert.Empty(repo.GetSetsForExercise(exId));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void FitNotesCsv_MixedKgsAndLbsAndBodyweight_ImportsAndConvertsCorrectly()
    {
        var (_, repo, path) = CreateTempRepo();
        var (_, repo2, path2) = CreateTempRepo();
        string csvPath = Path.Combine(System.IO.Path.GetTempPath(), $"ironsurface_fitnotes_{Guid.NewGuid():N}.csv");
        string exportPath = Path.Combine(System.IO.Path.GetTempPath(), $"ironsurface_export_{Guid.NewGuid():N}.csv");

        try
        {
            const string fitNotesSample = """
                Date,Exercise,Category,Weight,Weight Unit,Reps,Distance,Distance Unit,Time,Comment
                2023-06-24,Barbell Squat,Legs,20.4,kgs,5,,,,""
                2024-09-19,Barbell Squat,Legs,150.0,kgs,1,,,,""
                2024-10-29,Barbell Squat,Legs,100.0,kgs,6,,,,"Deload, focus on form"
                2024-09-29,Flat Barbell Bench Press,Chest,135.0,lbs,8,,,,""
                2025-05-09,Flat Barbell Bench Press,Chest,225.0,lbs,1,,,,""
                2024-09-30,Pull Up,Back,0.0,lbs,8,,,,""
                2024-11-29,Pull Up,Back,45.0,lbs,1,,,,""
                2025-02-04,Running (Treadmill),Cardio,,,,2.0,mi,0:18:05,""
                2026-09-24,Dead Hang (No Knurling),Forearms,,,,,,0:00:38,""
                """;
            File.WriteAllText(csvPath, fitNotesSample);

            var imported = CsvInterop.ImportFromCsv(csvPath, repo, WeightUnit.Lb);
            Assert.Equal(3, imported.ExercisesCreated); // Squat, Bench, Pull Up (Cardio + Dead Hang skipped)
            Assert.Equal(7, imported.SetsImported);
            Assert.Equal(2, imported.RowsSkipped);

            var squat = repo.GetExerciseByName("Barbell Squat")!;
            Assert.Equal("Legs", squat.MuscleGroup);
            var squatSets = repo.GetSetsForExercise(squat.Id);
            Assert.Equal(3, squatSets.Count);
            Assert.Contains(squatSets, s => Math.Abs(s.WeightKg - 150.0) < 1e-4 && s.Reps == 1);
            Assert.Contains(squatSets, s => Math.Abs(WeightConverter.ToDisplay(s.WeightKg, WeightUnit.Lb) - 330.693) < 0.05);
            Assert.Contains(squatSets, s => s.Notes == "Deload, focus on form");

            var bench = repo.GetExerciseByName("Flat Barbell Bench Press")!;
            Assert.Equal("Chest", bench.MuscleGroup);
            var benchSets = repo.GetSetsForExercise(bench.Id);
            Assert.Contains(benchSets, s => Math.Abs(WeightConverter.ToDisplay(s.WeightKg, WeightUnit.Lb) - 225.0) < 0.05 && s.Reps == 1);
            Assert.Contains(benchSets, s => Math.Abs(s.WeightKg - WeightConverter.LbToKg(135.0)) < 1e-4 && s.Reps == 8);

            var pullUp = repo.GetExerciseByName("Pull Up")!;
            var pullUpSets = repo.GetSetsForExercise(pullUp.Id);
            Assert.Equal(2, pullUpSets.Count);
            Assert.Contains(pullUpSets, s => Math.Abs(s.WeightKg) < 1e-6 && s.Reps == 8);
            var pullUpSurface = SurfaceBuilder.Build(pullUpSets, new SurfaceOptions { DisplayUnit = WeightUnit.Lb });
            Assert.Equal(SurfaceMode.Line, pullUpSurface.Mode);
            Assert.Equal(2, pullUpSurface.DataPoints.Count);
            var pullUpStats = ExerciseStatsCalculator.Calculate(pullUpSets);
            Assert.Equal(2, pullUpStats.TotalSets);

            // Round-trip export/import preserves units accurately
            var exportData = repo.GetExerciseSummaries()
                .Select(s => (s.Exercise, (IEnumerable<ExerciseSet>)repo.GetSetsForExercise(s.Exercise.Id)));
            CsvInterop.ExportToCsv(exportPath, exportData, WeightUnit.Kg);
            var reimported = CsvInterop.ImportFromCsv(exportPath, repo2, WeightUnit.Lb);
            Assert.Equal(3, reimported.ExercisesCreated);
            Assert.Equal(7, reimported.SetsImported);
            Assert.Equal(0, reimported.RowsSkipped);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path2)) File.Delete(path2);
            if (File.Exists(csvPath)) File.Delete(csvPath);
            if (File.Exists(exportPath)) File.Delete(exportPath);
        }
    }

    [Fact]
    public void DeleteExercisesAndDeleteAll_WorkCorrectly()
    {
        var (_, repo, path) = CreateTempRepo();
        try
        {
            int id1 = repo.AddExercise(new Exercise { Name = "Ex 1", MuscleGroup = "Chest" });
            int id2 = repo.AddExercise(new Exercise { Name = "Ex 2", MuscleGroup = "Back" });
            int id3 = repo.AddExercise(new Exercise { Name = "Ex 3", MuscleGroup = "Legs" });
            repo.AddSet(new ExerciseSet { ExerciseId = id1, Reps = 5, WeightKg = 60 });
            repo.AddSet(new ExerciseSet { ExerciseId = id2, Reps = 8, WeightKg = 40 });
            repo.AddSet(new ExerciseSet { ExerciseId = id3, Reps = 10, WeightKg = 100 });

            var summary = repo.GetDatasetSummary();
            Assert.Equal(3, summary.ExerciseCount);
            Assert.Equal(3, summary.TotalSets);

            repo.DeleteExercises([id1, id2]);
            var remaining = repo.GetExerciseSummaries();
            Assert.Single(remaining);
            Assert.Equal(id3, remaining[0].Exercise.Id);

            int deleted = repo.DeleteAllExercises();
            Assert.Equal(1, deleted);
            Assert.Empty(repo.GetExerciseSummaries());
            Assert.Equal(0, repo.GetDatasetSummary().ExerciseCount);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void CsvImport_MultilineNotesDuplicatesAndEquipmentInference_WorkCorrectly()
    {
        var (_, repo, path) = CreateTempRepo();
        string csvPath = Path.Combine(System.IO.Path.GetTempPath(), $"ironsurface_dup_{Guid.NewGuid():N}.csv");
        try
        {
            const string csv = "Date,Exercise,Category,Weight,Weight Unit,Reps,Comment\n" +
                               "2026-01-10,Dumbbell Incline Press,Chest,60,lbs,8,\"Line 1\nLine 2\"\n" +
                               "2026-01-10,Dumbbell Incline Press,Chest,60,lbs,8,\"Line 1\nLine 2\"\n" +
                               "2026-01-11,Cable Lateral Raise,Shoulders,20,lbs,12,\"\"\n" +
                               "2026-01-12,Pull Up,Back,0,lbs,10,\"\"\n";
            File.WriteAllText(csvPath, csv);

            var first = CsvInterop.ImportFromCsv(csvPath, repo, WeightUnit.Lb);
            Assert.Equal(3, first.ExercisesCreated);
            Assert.Equal(4, first.SetsImported); // Both identical sets on same day preserved
            Assert.Equal(0, first.RowsSkipped);

            var dbPress = repo.GetExerciseByName("Dumbbell Incline Press")!;
            Assert.Equal("Dumbbell", dbPress.Equipment);
            var dbSets = repo.GetSetsForExercise(dbPress.Id);
            Assert.Equal(2, dbSets.Count);
            Assert.Contains("Line 1", dbSets[0].Notes);
            Assert.Contains("Line 2", dbSets[0].Notes);

            Assert.Equal("Cable", repo.GetExerciseByName("Cable Lateral Raise")!.Equipment);
            Assert.Equal("Bodyweight", repo.GetExerciseByName("Pull Up")!.Equipment);

            // Re-importing the exact same file skips all 4 existing rows
            var second = CsvInterop.ImportFromCsv(csvPath, repo, WeightUnit.Lb);
            Assert.Equal(0, second.ExercisesCreated);
            Assert.Equal(0, second.SetsImported);
            Assert.Equal(4, second.RowsSkipped);
            Assert.Equal(4, repo.GetDatasetSummary().TotalSets);

            // UpdateExercise persists rename & metadata changes
            dbPress.Name = "Incline DB Press";
            dbPress.MuscleGroup = "Upper Chest";
            repo.UpdateExercise(dbPress);
            var updated = repo.GetExerciseByName("Incline DB Press");
            Assert.NotNull(updated);
            Assert.Equal("Upper Chest", updated!.MuscleGroup);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(csvPath)) File.Delete(csvPath);
        }
    }
}
