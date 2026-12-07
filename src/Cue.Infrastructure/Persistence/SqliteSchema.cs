using Microsoft.Data.Sqlite;

namespace Cue.Infrastructure.Persistence;

public static class SqliteSchema
{
    private const string Ddl = """
        CREATE TABLE IF NOT EXISTS meetings (
          id          TEXT PRIMARY KEY,
          started_at  TEXT NOT NULL,
          ended_at    TEXT NULL,
          summary_md  TEXT NULL,
          summary_path TEXT NULL,
          summary_is_fallback INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS segments (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          meeting_id  TEXT NOT NULL REFERENCES meetings(id),
          source      TEXT NOT NULL CHECK (source IN ('Me','System')),
          start_offset_ms INTEGER NOT NULL,
          text        TEXT NOT NULL CHECK (length(text) > 0),
          improved    INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS questions (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          meeting_id  TEXT NOT NULL REFERENCES meetings(id),
          text        TEXT NOT NULL,
          shown_at    TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS answers (
          id          INTEGER PRIMARY KEY AUTOINCREMENT,
          meeting_id  TEXT NOT NULL REFERENCES meetings(id),
          offset_ms   INTEGER NOT NULL,
          question    TEXT NOT NULL,
          text        TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_answers_meeting ON answers(meeting_id, offset_ms);
        CREATE INDEX IF NOT EXISTS ix_segments_meeting ON segments(meeting_id, start_offset_ms);
        CREATE INDEX IF NOT EXISTS ix_questions_meeting ON questions(meeting_id, shown_at);
        """;

    public static void EnsureCreated(SqliteConnection connection)
    {
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();

        using var command = connection.CreateCommand();
        command.CommandText = Ddl;
        command.ExecuteNonQuery();
        AddImprovedColumnIfMissing(connection);
    }

    /// <summary>Databases created before the text improvement lack the column; old rows read as not improved.</summary>
    private static void AddImprovedColumnIfMissing(SqliteConnection connection)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('segments') WHERE name = 'improved';";
        if ((long)check.ExecuteScalar()! > 0)
        {
            return;
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = "ALTER TABLE segments ADD COLUMN improved INTEGER NOT NULL DEFAULT 0;";
        alter.ExecuteNonQuery();
    }
}
