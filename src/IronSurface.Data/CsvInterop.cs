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
        sb.AppendLine("Date,Exercise,MuscleGroup,Reps,Weight,Unit,Notes");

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
        var content = File.ReadAllText(filePath);
        var records = ParseCsvRecords(content);
        if (records.Count < 2) return new CsvImportResult(0, 0, 0);

        var headers = records[0].Select(h => h.Trim().ToLowerInvariant()).ToList();

        int idxDate = FindColumn(headers, "date", "performedat", "performed_at");
        int idxExercise = FindColumn(headers, "exercise", "exercise name", "exercise_title", "movement", "lift");
        int idxMuscle = FindColumn(headers, "musclegroup", "muscle group", "muscle", "category");
        int idxReps = FindColumn(headers, "reps", "rep");
        int idxWeight = FindColumn(headers, "weight", "weight_kg", "weight_lbs", "weight (kg)", "weight (lb)", "weight (kgs)", "weight (lbs)");
        int idxUnit = FindColumn(headers, "weight unit", "weight_unit", "weightunit", "unit", "units");
        int idxNotes = FindColumn(headers, "notes", "note", "comment");

        if (idxDate < 0 || idxReps < 0 || idxWeight < 0)
            throw new InvalidOperationException("CSV must contain at least Date, Reps, and Weight columns.");

        bool headerImpliesKg = idxWeight >= 0 && IsUnitTokenPresent(headers[idxWeight], "kg", "kgs", "kilogram", "kilograms");
        bool headerImpliesLb = idxWeight >= 0 && IsUnitTokenPresent(headers[idxWeight], "lb", "lbs", "pound", "pounds");

        var exerciseCache = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var existingSetCountsByExercise = new Dictionary<int, Dictionary<SetDuplicateKey, int>>();
        var pendingSets = new List<ExerciseSet>();
        int createdExercises = 0;
        int skipped = 0;

        for (int i = 1; i < records.Count; i++)
        {
            var cols = records[i];
            if (cols.All(string.IsNullOrWhiteSpace)) continue;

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
                    existingSetCountsByExercise[exerciseId] = BuildExistingSetCounts(repo.GetSetsForExercise(exerciseId));
                }
                else
                {
                    string muscle = GetCol(cols, idxMuscle) ?? "Other";
                    exerciseId = repo.AddExercise(new Exercise
                    {
                        Name = exName,
                        MuscleGroup = string.IsNullOrWhiteSpace(muscle) ? "Other" : muscle.Trim(),
                        Equipment = InferEquipment(exName)
                    });
                    existingSetCountsByExercise[exerciseId] = new Dictionary<SetDuplicateKey, int>();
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

            double weightKg = WeightConverter.ToKg(weightVal, rowUnit);
            string notes = GetCol(cols, idxNotes)?.Trim() ?? string.Empty;

            // Count-based deduplication: skip rows that already existed before this import
            // while preserving multiple identical sets from the same workout inside the CSV.
            var key = new SetDuplicateKey(date, reps, Math.Round(weightKg, 3), notes);
            var counts = existingSetCountsByExercise[exerciseId];
            if (counts.TryGetValue(key, out int remaining) && remaining > 0)
            {
                counts[key] = remaining - 1;
                skipped++;
                continue;
            }

            pendingSets.Add(new ExerciseSet
            {
                ExerciseId = exerciseId,
                PerformedAt = date,
                Reps = reps,
                WeightKg = weightKg,
                Notes = notes
            });
        }

        if (pendingSets.Count > 0)
            repo.AddSetsBatch(pendingSets);

        return new CsvImportResult(createdExercises, pendingSets.Count, skipped);
    }

    private readonly record struct SetDuplicateKey(DateOnly Date, int Reps, double RoundedWeightKg, string Notes);

    private static Dictionary<SetDuplicateKey, int> BuildExistingSetCounts(IEnumerable<ExerciseSet> existingSets)
    {
        var counts = new Dictionary<SetDuplicateKey, int>();
        foreach (var s in existingSets)
        {
            var key = new SetDuplicateKey(s.PerformedAt, s.Reps, Math.Round(s.WeightKg, 3), s.Notes?.Trim() ?? string.Empty);
            counts[key] = counts.TryGetValue(key, out int c) ? c + 1 : 1;
        }
        return counts;
    }

    private static bool IsUnitTokenPresent(string header, params string[] tokens)
    {
        var parts = header.Split([' ', '_', '-', '(', ')', '/', '[', ']'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => tokens.Contains(p, StringComparer.OrdinalIgnoreCase));
    }

    private static string InferEquipment(string exerciseName)
    {
        string n = exerciseName.ToLowerInvariant();
        if (n.Contains("dumbbell") || n.Contains(" db ") || n.StartsWith("db ")) return "Dumbbell";
        if (n.Contains("kettlebell") || n.Contains(" kb ") || n.StartsWith("kb ")) return "Kettlebell";
        if (n.Contains("cable") || n.Contains("pulldown") || n.Contains("pushdown") || n.Contains("face pull")) return "Cable";
        if (n.Contains("machine") || n.Contains("smith") || n.Contains("leg press") || n.Contains("hack squat") ||
            n.Contains("pec deck") || n.Contains("chest press") || n.Contains("leg extension") || n.Contains("leg curl") ||
            n.Contains("seated calf")) return "Machine";
        if (n.Contains("barbell") || n.Contains(" bb ") || n.StartsWith("bb ") ||
            n.Contains("deadlift") || n.Contains("back squat") || n.Contains("front squat") || n.Contains("bench press") ||
            n.Contains("overhead press")) return "Barbell";
        if (n.Contains("pull up") || n.Contains("pull-up") || n.Contains("chin up") || n.Contains("chin-up") ||
            n.Contains("push up") || n.Contains("push-up") || n.Contains("dip") || n.Contains("bodyweight") ||
            n.Contains("plank") || n.Contains("hanging")) return "Bodyweight";
        return "Other";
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

    /// <summary>
    /// RFC-4180 CSV parser that handles quoted fields containing commas, escaped quotes, and embedded newlines.
    /// </summary>
    private static List<List<string>> ParseCsvRecords(string content)
    {
        var records = new List<List<string>>();
        var row = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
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
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    row.Add(current.ToString());
                    current.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
                        i++;
                    row.Add(current.ToString());
                    current.Clear();
                    records.Add(row);
                    row = new List<string>();
                }
                else
                {
                    current.Append(c);
                }
            }
        }

        if (current.Length > 0 || row.Count > 0)
        {
            row.Add(current.ToString());
            records.Add(row);
        }

        return records;
    }
}
