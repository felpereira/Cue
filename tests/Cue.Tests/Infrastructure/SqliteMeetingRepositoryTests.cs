using Cue.Domain;
using Cue.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace Cue.Tests.Infrastructure;

public sealed class SqliteMeetingRepositoryTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"cue-test-{Guid.NewGuid():N}.db");
    private string ConnectionString => $"Data Source={path}";

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    private static Meeting StartedMeeting()
    {
        var meeting = new Meeting(Guid.NewGuid());
        meeting.Start(new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero));
        return meeting;
    }

    [Fact]
    public async Task RoundTripsMeetingSegmentsQuestions()
    {
        using var repository = new SqliteMeetingRepository(ConnectionString);
        var meeting = StartedMeeting();
        await repository.SaveMeetingAsync(meeting, CancellationToken.None);
        await repository.AppendSegmentAsync(
            new TranscriptSegment(meeting.Id, AudioSource.System, TimeSpan.FromSeconds(9), "vamos começar"), CancellationToken.None);
        await repository.AppendSegmentAsync(
            new TranscriptSegment(meeting.Id, AudioSource.Me, TimeSpan.FromSeconds(5), "bom dia"), CancellationToken.None);
        var shownAt = new DateTimeOffset(2026, 11, 19, 10, 7, 0, TimeSpan.Zero);
        await repository.AppendQuestionAsync(
            new SuggestedQuestion(meeting.Id, "O que são verticalizadas?", shownAt), CancellationToken.None);
        meeting.End(new DateTimeOffset(2026, 11, 19, 10, 30, 0, TimeSpan.Zero));
        await repository.SaveMeetingAsync(meeting, CancellationToken.None);
        await repository.SaveSummaryAsync(
            meeting.Id, new MeetingSummary("# resumo", shownAt, IsFallback: true), @"C:\Cue\a.md", CancellationToken.None);

        var segments = await repository.ListSegmentsAsync(meeting.Id, CancellationToken.None);
        var questions = await repository.ListQuestionsAsync(meeting.Id, CancellationToken.None);

        Assert.Equal(["bom dia", "vamos começar"], segments.Select(s => s.Text));
        Assert.Equal([AudioSource.Me, AudioSource.System], segments.Select(s => s.Source));
        Assert.Equal(TimeSpan.FromSeconds(5), segments[0].StartOffset);
        var question = Assert.Single(questions);
        Assert.Equal("O que são verticalizadas?", question.Text);
        Assert.Equal(shownAt, question.ShownAt);

        await using var raw = new SqliteConnection(ConnectionString);
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = "SELECT ended_at, summary_md, summary_path, summary_is_fallback FROM meetings";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("2026-11-19T10:30:00.0000000+00:00", reader.GetString(0));
        Assert.Equal("# resumo", reader.GetString(1));
        Assert.Equal(@"C:\Cue\a.md", reader.GetString(2));
        Assert.Equal(1, reader.GetInt32(3));
    }

    [Fact]
    public async Task EnforcesSourceCheck()
    {
        using var repository = new SqliteMeetingRepository(ConnectionString);
        var meeting = StartedMeeting();
        await repository.SaveMeetingAsync(meeting, CancellationToken.None);

        await using var raw = new SqliteConnection(ConnectionString);
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText =
            "INSERT INTO segments (meeting_id, source, start_offset_ms, text) VALUES ($id, 'Alien', 0, 'x')";
        command.Parameters.AddWithValue("$id", meeting.Id.ToString());

        Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
    }

    [Fact]
    public async Task ReopeningKeepsExistingDataAndSchema()
    {
        var meeting = StartedMeeting();
        using (var first = new SqliteMeetingRepository(ConnectionString))
        {
            await first.SaveMeetingAsync(meeting, CancellationToken.None);
            await first.AppendSegmentAsync(
                new TranscriptSegment(meeting.Id, AudioSource.Me, TimeSpan.Zero, "persistido"), CancellationToken.None);
        }

        using var second = new SqliteMeetingRepository(ConnectionString);

        var segments = await second.ListSegmentsAsync(meeting.Id, CancellationToken.None);
        Assert.Equal("persistido", Assert.Single(segments).Text);
    }
}
