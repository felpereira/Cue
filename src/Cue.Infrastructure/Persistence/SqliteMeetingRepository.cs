using System.Globalization;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Data.Sqlite;

namespace Cue.Infrastructure.Persistence;

/// <summary>SQLite persistence over a single serialized connection with parameterized SQL.</summary>
public sealed class SqliteMeetingRepository : IMeetingRepository, IDisposable
{
    private readonly SqliteConnection connection;
    private readonly SemaphoreSlim gate = new(1, 1);

    public SqliteMeetingRepository(string connectionString)
    {
        connection = new SqliteConnection(connectionString);
        connection.Open();
        SqliteSchema.EnsureCreated(connection);
    }

    public Task SaveMeetingAsync(Meeting meeting, CancellationToken cancellationToken) =>
        ExecuteAsync(
            """
            INSERT INTO meetings (id, started_at, ended_at) VALUES ($id, $started, $ended)
            ON CONFLICT(id) DO UPDATE SET started_at = excluded.started_at, ended_at = excluded.ended_at;
            """,
            command =>
            {
                command.Parameters.AddWithValue("$id", meeting.Id.ToString());
                command.Parameters.AddWithValue("$started", FormatTime(meeting.StartedAt ?? DateTimeOffset.UtcNow));
                command.Parameters.AddWithValue("$ended", meeting.EndedAt is { } ended ? FormatTime(ended) : DBNull.Value);
            },
            cancellationToken);

    public Task AppendSegmentAsync(TranscriptSegment segment, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "INSERT INTO segments (meeting_id, source, start_offset_ms, text, improved) VALUES ($meeting, $source, $offset, $text, $improved);",
            command =>
            {
                command.Parameters.AddWithValue("$meeting", segment.MeetingId.ToString());
                command.Parameters.AddWithValue("$source", segment.Source.ToString());
                command.Parameters.AddWithValue("$offset", (long)segment.StartOffset.TotalMilliseconds);
                command.Parameters.AddWithValue("$text", segment.Text);
                command.Parameters.AddWithValue("$improved", segment.IsImproved ? 1 : 0);
            },
            cancellationToken);

    public Task UpdateSegmentAsync(TranscriptSegment segment, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "UPDATE segments SET text = $text, improved = $improved WHERE meeting_id = $meeting AND source = $source AND start_offset_ms = $offset;",
            command =>
            {
                command.Parameters.AddWithValue("$meeting", segment.MeetingId.ToString());
                command.Parameters.AddWithValue("$source", segment.Source.ToString());
                command.Parameters.AddWithValue("$offset", (long)segment.StartOffset.TotalMilliseconds);
                command.Parameters.AddWithValue("$text", segment.Text);
                command.Parameters.AddWithValue("$improved", segment.IsImproved ? 1 : 0);
            },
            cancellationToken);

    public Task AppendQuestionAsync(SuggestedQuestion question, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "INSERT INTO questions (meeting_id, text, shown_at) VALUES ($meeting, $text, $shown);",
            command =>
            {
                command.Parameters.AddWithValue("$meeting", question.MeetingId.ToString());
                command.Parameters.AddWithValue("$text", question.Text);
                command.Parameters.AddWithValue("$shown", FormatTime(question.ShownAt));
            },
            cancellationToken);

    public Task AppendAnswerAsync(QuestionAnswer answer, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "INSERT INTO answers (meeting_id, offset_ms, question, text) VALUES ($meeting, $offset, $question, $text);",
            command =>
            {
                command.Parameters.AddWithValue("$meeting", answer.MeetingId.ToString());
                command.Parameters.AddWithValue("$offset", (long)answer.Offset.TotalMilliseconds);
                command.Parameters.AddWithValue("$question", answer.Question);
                command.Parameters.AddWithValue("$text", answer.Text);
            },
            cancellationToken);

    public async Task<IReadOnlyList<QuestionAnswer>> ListAnswersAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        var answers = new List<QuestionAnswer>();
        await QueryAsync(
            "SELECT offset_ms, question, text FROM answers WHERE meeting_id = $meeting ORDER BY offset_ms, id;",
            command => command.Parameters.AddWithValue("$meeting", meetingId.ToString()),
            reader => answers.Add(new QuestionAnswer(
                meetingId,
                TimeSpan.FromMilliseconds(reader.GetInt64(0)),
                reader.GetString(1),
                reader.GetString(2))),
            cancellationToken);
        return answers;
    }

    public Task SaveSummaryAsync(Guid meetingId, MeetingSummary summary, string? filePath, CancellationToken cancellationToken) =>
        ExecuteAsync(
            "UPDATE meetings SET summary_md = $markdown, summary_path = $path, summary_is_fallback = $fallback WHERE id = $id;",
            command =>
            {
                command.Parameters.AddWithValue("$id", meetingId.ToString());
                command.Parameters.AddWithValue("$markdown", summary.Markdown);
                command.Parameters.AddWithValue("$path", (object?)filePath ?? DBNull.Value);
                command.Parameters.AddWithValue("$fallback", summary.IsFallback ? 1 : 0);
            },
            cancellationToken);

    public async Task<IReadOnlyList<TranscriptSegment>> ListSegmentsAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        var segments = new List<TranscriptSegment>();
        await QueryAsync(
            "SELECT source, start_offset_ms, text, improved FROM segments WHERE meeting_id = $meeting ORDER BY start_offset_ms, id;",
            command => command.Parameters.AddWithValue("$meeting", meetingId.ToString()),
            reader => segments.Add(new TranscriptSegment(
                meetingId,
                Enum.Parse<AudioSource>(reader.GetString(0)),
                TimeSpan.FromMilliseconds(reader.GetInt64(1)),
                reader.GetString(2),
                reader.GetInt32(3) == 1)),
            cancellationToken);
        return segments;
    }

    public async Task<IReadOnlyList<SuggestedQuestion>> ListQuestionsAsync(Guid meetingId, CancellationToken cancellationToken)
    {
        var questions = new List<SuggestedQuestion>();
        await QueryAsync(
            "SELECT text, shown_at FROM questions WHERE meeting_id = $meeting ORDER BY shown_at, id;",
            command => command.Parameters.AddWithValue("$meeting", meetingId.ToString()),
            reader => questions.Add(new SuggestedQuestion(
                meetingId,
                reader.GetString(0),
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture))),
            cancellationToken);
        return questions;
    }

    public void Dispose()
    {
        connection.Dispose();
        gate.Dispose();
    }

    private static string FormatTime(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    private async Task ExecuteAsync(string sql, Action<SqliteCommand> bind, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            bind(command);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task QueryAsync(string sql, Action<SqliteCommand> bind, Action<SqliteDataReader> read, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            bind(command);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                read(reader);
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
