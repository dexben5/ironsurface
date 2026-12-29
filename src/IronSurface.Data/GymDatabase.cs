using Microsoft.Data.Sqlite;

namespace IronSurface.Data;

public sealed class GymDatabase
{
    public string DatabasePath { get; }
    private readonly string _connectionString;

    public GymDatabase(string? databasePath = null)
    {
        DatabasePath = databasePath ?? GetDefaultDatabasePath();
        var dir = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true
        }.ToString();
    }

    public static string GetDefaultDatabasePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(appData, "IronSurface", "gymdata.db");
    }

    public SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    public void Initialize()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS Exercises (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                MuscleGroup TEXT NOT NULL DEFAULT 'Other',
                Equipment TEXT NOT NULL DEFAULT 'Barbell',
                Notes TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL
            );

            CREATE UNIQUE INDEX IF NOT EXISTS IX_Exercises_Name ON Exercises (Name COLLATE NOCASE);

            CREATE TABLE IF NOT EXISTS ExerciseSets (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ExerciseId INTEGER NOT NULL,
                PerformedAt TEXT NOT NULL,
                Reps INTEGER NOT NULL,
                WeightKg REAL NOT NULL,
                Rpe REAL NULL,
                IsWarmup INTEGER NOT NULL DEFAULT 0,
                Notes TEXT NOT NULL DEFAULT '',
                CreatedAt TEXT NOT NULL,
                FOREIGN KEY (ExerciseId) REFERENCES Exercises(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ExerciseSets_ExerciseDate
                ON ExerciseSets (ExerciseId, PerformedAt);

            CREATE TABLE IF NOT EXISTS AppSettings (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }
}
