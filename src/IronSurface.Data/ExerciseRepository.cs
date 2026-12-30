using System.Globalization;
using IronSurface.Core.Models;
using Microsoft.Data.Sqlite;

namespace IronSurface.Data;

public sealed record ExerciseSummary(
    Exercise Exercise,
    int WorkingSetCount,
    double BestWeightKg,
    DateOnly? LastPerformed);

public sealed record DatasetSummary(
    int ExerciseCount,
    int TotalSets,
    DateOnly? FirstDate,
    DateOnly? LastDate);

public sealed class ExerciseRepository
{
    private readonly GymDatabase _db;

    public ExerciseRepository(GymDatabase db)
    {
        _db = db;
    }

    public List<ExerciseSummary> GetExerciseSummaries()
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT e.Id, e.Name, e.MuscleGroup, e.Equipment, e.Notes, e.CreatedAt,
                   COUNT(s.Id) AS SetCount,
                   COALESCE(MAX(s.WeightKg), 0) AS BestWeightKg,
                   MAX(s.PerformedAt) AS LastDate
            FROM Exercises e
            LEFT JOIN ExerciseSets s ON s.ExerciseId = e.Id
            GROUP BY e.Id
            ORDER BY e.MuscleGroup, e.Name;
            """;

        var list = new List<ExerciseSummary>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var ex = new Exercise
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                MuscleGroup = reader.GetString(2),
                Equipment = reader.GetString(3),
                Notes = reader.GetString(4),
                CreatedAt = ParseDateTime(reader.GetString(5))
            };

            DateOnly? lastDate = reader.IsDBNull(8)
                ? null
                : DateOnly.ParseExact(reader.GetString(8), "yyyy-MM-dd", CultureInfo.InvariantCulture);

            list.Add(new ExerciseSummary(
                ex,
                reader.GetInt32(6),
                reader.GetDouble(7),
                lastDate));
        }

        return list;
    }

    public DatasetSummary GetDatasetSummary()
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT (SELECT COUNT(*) FROM Exercises),
                   COUNT(*),
                   MIN(PerformedAt),
                   MAX(PerformedAt)
            FROM ExerciseSets;
            """;
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return new DatasetSummary(0, 0, null, null);

        DateOnly? first = reader.IsDBNull(2)
            ? null
            : DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        DateOnly? last = reader.IsDBNull(3)
            ? null
            : DateOnly.ParseExact(reader.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture);

        return new DatasetSummary(reader.GetInt32(0), reader.GetInt32(1), first, last);
    }

    public Exercise? GetExerciseByName(string name)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, MuscleGroup, Equipment, Notes, CreatedAt FROM Exercises WHERE Name = $name COLLATE NOCASE;";
        cmd.Parameters.AddWithValue("$name", name.Trim());
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;

        return new Exercise
        {
            Id = reader.GetInt32(0),
            Name = reader.GetString(1),
            MuscleGroup = reader.GetString(2),
            Equipment = reader.GetString(3),
            Notes = reader.GetString(4),
            CreatedAt = ParseDateTime(reader.GetString(5))
        };
    }

    public int AddExercise(Exercise exercise)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Exercises (Name, MuscleGroup, Equipment, Notes, CreatedAt)
            VALUES ($name, $group, $equip, $notes, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", exercise.Name.Trim());
        cmd.Parameters.AddWithValue("$group", exercise.MuscleGroup.Trim());
        cmd.Parameters.AddWithValue("$equip", exercise.Equipment.Trim());
        cmd.Parameters.AddWithValue("$notes", exercise.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", exercise.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
        var id = Convert.ToInt32(cmd.ExecuteScalar());
        exercise.Id = id;
        return id;
    }

    public void UpdateExercise(Exercise exercise)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Exercises
            SET Name = $name, MuscleGroup = $group, Equipment = $equip, Notes = $notes
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", exercise.Id);
        cmd.Parameters.AddWithValue("$name", exercise.Name.Trim());
        cmd.Parameters.AddWithValue("$group", exercise.MuscleGroup.Trim());
        cmd.Parameters.AddWithValue("$equip", exercise.Equipment.Trim());
        cmd.Parameters.AddWithValue("$notes", exercise.Notes ?? string.Empty);
        cmd.ExecuteNonQuery();
    }

    public void DeleteExercise(int exerciseId)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Exercises WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", exerciseId);
        cmd.ExecuteNonQuery();
    }

    public void DeleteExercises(IEnumerable<int> exerciseIds)
    {
        var ids = exerciseIds.Distinct().ToList();
        if (ids.Count == 0) return;

        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM Exercises WHERE Id = $id;";
        var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
        foreach (var id in ids)
        {
            pId.Value = id;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public int DeleteAllExercises()
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Exercises;";
        return cmd.ExecuteNonQuery();
    }

    public List<ExerciseSet> GetSetsForExercise(int exerciseId)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, ExerciseId, PerformedAt, Reps, WeightKg, Notes, CreatedAt
            FROM ExerciseSets
            WHERE ExerciseId = $id
            ORDER BY PerformedAt DESC, Id DESC;
            """;
        cmd.Parameters.AddWithValue("$id", exerciseId);

        var list = new List<ExerciseSet>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new ExerciseSet
            {
                Id = reader.GetInt32(0),
                ExerciseId = reader.GetInt32(1),
                PerformedAt = DateOnly.ParseExact(reader.GetString(2), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Reps = reader.GetInt32(3),
                WeightKg = reader.GetDouble(4),
                Notes = reader.GetString(5),
                CreatedAt = ParseDateTime(reader.GetString(6))
            });
        }
        return list;
    }

    public int AddSet(ExerciseSet set)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ExerciseSets (ExerciseId, PerformedAt, Reps, WeightKg, Notes, CreatedAt)
            VALUES ($eid, $date, $reps, $weight, $notes, $created);
            SELECT last_insert_rowid();
            """;
        BindSet(cmd, set);
        var id = Convert.ToInt32(cmd.ExecuteScalar());
        set.Id = id;
        return id;
    }

    public void AddSetsBatch(IEnumerable<ExerciseSet> sets)
    {
        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ExerciseSets (ExerciseId, PerformedAt, Reps, WeightKg, Notes, CreatedAt)
            VALUES ($eid, $date, $reps, $weight, $notes, $created);
            """;

        var pEid = cmd.Parameters.Add("$eid", SqliteType.Integer);
        var pDate = cmd.Parameters.Add("$date", SqliteType.Text);
        var pReps = cmd.Parameters.Add("$reps", SqliteType.Integer);
        var pWeight = cmd.Parameters.Add("$weight", SqliteType.Real);
        var pNotes = cmd.Parameters.Add("$notes", SqliteType.Text);
        var pCreated = cmd.Parameters.Add("$created", SqliteType.Text);

        foreach (var set in sets)
        {
            pEid.Value = set.ExerciseId;
            pDate.Value = set.PerformedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            pReps.Value = set.Reps;
            pWeight.Value = set.WeightKg;
            pNotes.Value = set.Notes ?? string.Empty;
            pCreated.Value = set.CreatedAt.ToString("O", CultureInfo.InvariantCulture);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public void UpdateSet(ExerciseSet set)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ExerciseSets
            SET PerformedAt = $date, Reps = $reps, WeightKg = $weight, Notes = $notes
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", set.Id);
        BindSet(cmd, set);
        cmd.ExecuteNonQuery();
    }

    public void DeleteSet(int setId)
    {
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM ExerciseSets WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", setId);
        cmd.ExecuteNonQuery();
    }

    public AppSettings LoadSettings()
    {
        var settings = new AppSettings();
        using var conn = _db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Key, Value FROM AppSettings;";
        using var reader = cmd.ExecuteReader();
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
            dict[reader.GetString(0)] = reader.GetString(1);

        if (dict.TryGetValue(nameof(AppSettings.PreferredUnit), out var u) && Enum.TryParse<WeightUnit>(u, out var unit))
            settings.PreferredUnit = unit;
        if (dict.TryGetValue(nameof(AppSettings.Colormap), out var c) && Enum.TryParse<ColormapType>(c, out var cm))
            settings.Colormap = cm;
        if (dict.TryGetValue(nameof(AppSettings.Extrapolation), out var ex) && Enum.TryParse<ExtrapolationMode>(ex, out var em))
            settings.Extrapolation = em;
        if (dict.TryGetValue(nameof(AppSettings.Aggregation), out var ag) && Enum.TryParse<SurfaceAggregation>(ag, out var agg))
            settings.Aggregation = agg;
        if (dict.TryGetValue(nameof(AppSettings.ShowPoints), out var sp) && bool.TryParse(sp, out var showPts))
            settings.ShowPoints = showPts;
        if (dict.TryGetValue(nameof(AppSettings.ShowWireframe), out var sw) && bool.TryParse(sw, out var showWire))
            settings.ShowWireframe = showWire;
        if (dict.TryGetValue(nameof(AppSettings.ShowContours), out var sc) && bool.TryParse(sc, out var showCon))
            settings.ShowContours = showCon;
        if (dict.TryGetValue(nameof(AppSettings.ShowDropLines), out var sd) && bool.TryParse(sd, out var showDrop))
            settings.ShowDropLines = showDrop;
        if (dict.TryGetValue(nameof(AppSettings.ShowCrosshair), out var sch) && bool.TryParse(sch, out var showCross))
            settings.ShowCrosshair = showCross;
        if (dict.TryGetValue(nameof(AppSettings.Smoothing), out var sm) &&
            double.TryParse(sm, NumberStyles.Float, CultureInfo.InvariantCulture, out var smooth))
            settings.Smoothing = Math.Clamp(smooth, 0, 1);
        if (dict.TryGetValue(nameof(AppSettings.LastExerciseId), out var le) && int.TryParse(le, out var lastId))
            settings.LastExerciseId = lastId;
        if (dict.TryGetValue(nameof(AppSettings.IsDarkMode), out var dm) && bool.TryParse(dm, out var isDark))
            settings.IsDarkMode = isDark;

        return settings;
    }

    public void SaveSettings(AppSettings settings)
    {
        var entries = new Dictionary<string, string>
        {
            [nameof(AppSettings.PreferredUnit)] = settings.PreferredUnit.ToString(),
            [nameof(AppSettings.Colormap)] = settings.Colormap.ToString(),
            [nameof(AppSettings.Extrapolation)] = settings.Extrapolation.ToString(),
            [nameof(AppSettings.Aggregation)] = settings.Aggregation.ToString(),
            [nameof(AppSettings.ShowPoints)] = settings.ShowPoints.ToString(),
            [nameof(AppSettings.ShowWireframe)] = settings.ShowWireframe.ToString(),
            [nameof(AppSettings.ShowContours)] = settings.ShowContours.ToString(),
            [nameof(AppSettings.ShowDropLines)] = settings.ShowDropLines.ToString(),
            [nameof(AppSettings.ShowCrosshair)] = settings.ShowCrosshair.ToString(),
            [nameof(AppSettings.Smoothing)] = settings.Smoothing.ToString("0.####", CultureInfo.InvariantCulture),
            [nameof(AppSettings.LastExerciseId)] = settings.LastExerciseId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            [nameof(AppSettings.IsDarkMode)] = settings.IsDarkMode.ToString()
        };

        using var conn = _db.OpenConnection();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO AppSettings (Key, Value) VALUES ($k, $v)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;
            """;
        var pk = cmd.Parameters.Add("$k", SqliteType.Text);
        var pv = cmd.Parameters.Add("$v", SqliteType.Text);
        foreach (var (k, v) in entries)
        {
            pk.Value = k;
            pv.Value = v;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static void BindSet(SqliteCommand cmd, ExerciseSet set)
    {
        cmd.Parameters.AddWithValue("$eid", set.ExerciseId);
        cmd.Parameters.AddWithValue("$date", set.PerformedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$reps", set.Reps);
        cmd.Parameters.AddWithValue("$weight", set.WeightKg);
        cmd.Parameters.AddWithValue("$notes", set.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$created", set.CreatedAt.ToString("O", CultureInfo.InvariantCulture));
    }

    private static DateTime ParseDateTime(string text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
            ? dt
            : DateTime.UtcNow;
}
