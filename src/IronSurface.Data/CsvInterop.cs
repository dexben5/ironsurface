using System.Globalization;
using System.Text;
using IronSurface.Core.Models;

namespace IronSurface.Data;

public sealed record CsvImportResult(int ExercisesCreated, int SetsImported, int RowsSkipped);

public static class CsvInterop
{
    public static void ExportToCsv(
        string filePath,
        IEnumerable<(Exercise Exercise, IEnumerable<ExerciseSet> Sets)> data,
        WeightUnit unit)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Date,Exercise,MuscleGroup,Reps,Weight,Unit,RPE,IsWarmup,Notes");

        string unitLabel = WeightConverter.UnitLabel(unit);
        foreach (var (exercise, sets) in data)
        {
            foreach (var s in sets.OrderBy(x => x.PerformedAt).ThenBy(x => x.Id))
            {
                double displayWeight = WeightConverter.ToDisplay(s.WeightKg, unit);
                sb.Append(s.PerformedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(Escape(exercise.Name)).Append(',');
                sb.Append(Escape(exercise.MuscleGroup)).Append(',');
                sb.Append(s.Reps.ToString(CultureInfo.InvariantCulture)).Append(',');
                sb.Append(displayWeight.ToString("0.##", CultureInfo.InvariantCulture)).Append(',');
                sb.Append(unitLabel).Append(',');
                sb.Append(s.Rpe?.ToString("0.#", CultureInfo.InvariantCulture) ?? string.Empty).Append(',');
                sb.Append(s.IsWarmup ? "true" : "false").Append(',');
                sb.AppendLine(Escape(s.Notes));
            }
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(false));
    }

    public static CsvImportResult ImportFromCsv(
        string filePath,
        ExerciseRepository repo,
        WeightUnit defaultUnit,
        string? fallbackExerciseName = null)
    {
        var lines = File.ReadAllLines(filePath);
        if (lines.Length < 2) return new CsvImportResult(0, 0, 0);

        var headers = ParseCsvLine(lines[0]).Select(h => h.Trim().ToLowerInvariant()).ToList();

        int idxDate = FindColumn(headers, "date", "performedat", "performed_at");
        int idxExercise = FindColumn(headers, "exercise", "exercise name", "exercise_title", "movement", "lift");
        int idxMuscle = FindColumn(headers, "musclegroup", "muscle group", "muscle", "category");
        int idxReps = FindColumn(headers, "reps", "rep");
        int idxWeight = FindColumn(headers, "weight", "weight_kg", "weight_lbs", "weight (kg)", "weight (lb)", "weight (kgs)", "weight (lbs)");
        int idxUnit = FindColumn(headers, "weight unit", "weight_unit", "weightunit", "unit", "units");
        int idxRpe = FindColumn(headers, "rpe");
        int idxWarmup = FindColumn(headers, "iswarmup", "is_warmup", "warmup", "set order", "set_type");
        int idxNotes = FindColumn(headers, "notes", "note", "comment");

        if (idxDate < 0 || idxReps < 0 || idxWeight < 0)
            throw new InvalidOperationException("CSV must contain at least Date, Reps, and Weight columns.");

        bool headerImpliesKg = idxWeight >= 0 && headers[idxWeight].Contains("kg");
        bool headerImpliesLb = idxWeight >= 0 && headers[idxWeight].Contains("lb");

        var exerciseCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var pendingSets = new List<ExerciseSet>();
        int createdExercises = 0;
        int skipped = 0;

        for (int i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cols = ParseCsvLine(lines[i]);

            string? dateStr = GetCol(cols, idxDate);
            string? repsStr = GetCol(cols, idxReps);
            string? weightStr = GetCol(cols, idxWeight);

            if (!TryParseDate(dateStr, out var date) ||
                !int.TryParse(repsStr?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var reps) || reps <= 0 ||
                !double.TryParse(weightStr?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var weightVal) || weightVal < 0)
            {
                skipped++;
                continue;
            }

            string exName = (idxExercise >= 0 ? GetCol(cols, idxExercise) : null) ?? fallbackExerciseName ?? string.Empty;
            exName = exName.Trim();
            if (string.IsNullOrEmpty(exName))
            {
                skipped++;
                continue;
            }

            if (!exerciseCache.TryGetValue(exName, out int exerciseId))
            {
                var existing = repo.GetExerciseByName(exName);
                if (existing != null)
                {
                    exerciseId = existing.Id;
                }
                else
                {
                    string muscle = GetCol(cols, idxMuscle) ?? "Other";
                    exerciseId = repo.AddExercise(new Exercise
                    {
                        Name = exName,
                        MuscleGroup = string.IsNullOrWhiteSpace(muscle) ? "Other" : muscle.Trim(),
                        Equipment = "Barbell"
                    });
                    createdExercises++;
                }
                exerciseCache[exName] = exerciseId;
            }

            WeightUnit rowUnit = defaultUnit;
            if (headerImpliesKg) rowUnit = WeightUnit.Kg;
            else if (headerImpliesLb) rowUnit = WeightUnit.Lb;

            string? unitText = GetCol(cols, idxUnit);
            if (!string.IsNullOrWhiteSpace(unitText))
            {
                var u = unitText.Trim().ToLowerInvariant();
                if (u is "kg" or "kgs" or "kilogram" or "kilograms" or "kilo" or "kilos") rowUnit = WeightUnit.Kg;
                else if (u is "lb" or "lbs" or "pound" or "pounds") rowUnit = WeightUnit.Lb;
            }

            double? rpe = null;
            if (double.TryParse(GetCol(cols, idxRpe), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedRpe))
                rpe = parsedRpe;

            bool isWarmup = false;
            var warmupRaw = GetCol(cols, idxWarmup)?.Trim().ToLowerInvariant();
            if (warmupRaw is "true" or "1" or "yes" or "w" or "warmup" or "warm-up")
                isWarmup = true;

            pendingSets.Add(new ExerciseSet
            {
                ExerciseId = exerciseId,
                PerformedAt = date,
                Reps = reps,
                WeightKg = WeightConverter.ToKg(weightVal, rowUnit),
                Rpe = rpe,
                IsWarmup = isWarmup,
                Notes = GetCol(cols, idxNotes)?.Trim() ?? string.Empty
            });
        }

        if (pendingSets.Count > 0)
            repo.AddSetsBatch(pendingSets);

        return new CsvImportResult(createdExercises, pendingSets.Count, skipped);
    }

    private static bool TryParseDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();

        if (DateOnly.TryParse(text, CultureInfo.InvariantCulture, out date))
            return true;
        if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt))
        {
            date = DateOnly.FromDateTime(dt);
            return true;
        }
        return false;
    }

    private static int FindColumn(List<string> headers, params string[] names)
    {
        foreach (var n in names)
        {
            int idx = headers.IndexOf(n);
            if (idx >= 0) return idx;
        }
        return -1;
    }

    private static string? GetCol(List<string> cols, int idx) =>
        idx >= 0 && idx < cols.Count ? cols[idx] : null;

    private static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else
            {
                if (c == '"')
                    inQuotes = true;
                else if (c == ',')
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
        }
        result.Add(current.ToString());
        return result;
    }
}
