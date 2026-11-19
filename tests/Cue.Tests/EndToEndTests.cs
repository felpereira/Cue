using Cue.Application;
using Cue.Domain;
using Cue.Infrastructure.Files;
using Cue.Infrastructure.Persistence;
using Cue.Tests.Application;
using Microsoft.Data.Sqlite;

namespace Cue.Tests;

public sealed class EndToEndTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"cue-e2e-{Guid.NewGuid():N}");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void Speak(FakeCaptureSource source)
    {
        var tone = new short[16000];
        for (var i = 0; i < tone.Length; i++)
        {
            tone[i] = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 16000));
        }

        source.Emit(tone);
        source.Emit(new short[16000]);
    }

    private static async Task WaitForSegmentsAsync(SqliteMeetingRepository repository, Guid meetingId, int expected)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if ((await repository.ListSegmentsAsync(meetingId, CancellationToken.None)).Count >= expected)
            {
                return;
            }

            await Task.Delay(50);
        }
    }

    private static string Corrected(string user)
    {
        const string marker = "Fala a corrigir: ";
        var line = user.Split('\n').FirstOrDefault(l => l.StartsWith(marker, StringComparison.Ordinal));
        return (line is null ? user : line[marker.Length..].TrimEnd('\r')) + ".";
    }

    [Fact]
    public async Task FullCycleProducesSegmentsQuestionsAndSummary()
    {
        Directory.CreateDirectory(root);
        using var repository = new SqliteMeetingRepository($"Data Source={Path.Combine(root, "cue.db")}");
        var llm = new FakeLlm((system, user) => system.StartsWith("Você corrige", StringComparison.Ordinal)
            ? Corrected(user)
            : system.Contains("jargão não explicado", StringComparison.Ordinal)
            ? "{\"perguntas\":[\"O que são verticalizadas?\"]}"
            : "{\"contexto\":\"Reunião de planejamento\",\"decisoes\":\"- Adotar verticalizadas\",\"acoes\":\"- Ana revisa\"," +
              "\"duvidas_em_aberto\":\"- Prazo\",\"termos_explicados\":\"- verticalizadas: ...\"}");
        var notifier = new FakeNotifier();
        var clock = new FakeClock();
        var summary = new SummaryService(
            llm, repository, new MarkdownFileWriter(Path.Combine(root, "out")), notifier, clock,
            new ListLogger<SummaryService>());
        var me = new FakeCaptureSource(AudioSource.Me);
        var system = new FakeCaptureSource(AudioSource.System);
        var transcriber = new FakeTranscriber(call => call == 1 ? "bom dia pessoal" : "as verticalizadas subiram");
        var session = new MeetingSession(
            [me, system], transcriber, repository, summary, notifier, new FakeIndicator(), clock,
            new ListLogger<MeetingSession>(), new ListLogger<TranscriptionPipeline>(),
            improver: new SegmentImprover(llm, new ListLogger<SegmentImprover>()));
        var cycle = new SuggestionCycle(llm, repository, notifier, clock, new ListLogger<SuggestionCycle>(), flush: session);

        await session.StartAsync(CancellationToken.None);
        var meetingId = session.Current!.Id;
        Speak(me);
        Speak(system);
        await WaitForSegmentsAsync(repository, meetingId, expected: 2);
        await cycle.RunAsync(meetingId, CancellationToken.None);
        await session.StopAsync(CancellationToken.None);

        var segments = await repository.ListSegmentsAsync(meetingId, CancellationToken.None);
        Assert.Equal(2, segments.Count);
        Assert.All(segments, s => Assert.True(s.IsImproved));
        Assert.Contains(segments, s => s.Text == "as verticalizadas subiram.");
        Assert.Contains(segments, s => s.Source == AudioSource.Me);
        Assert.Contains(segments, s => s.Source == AudioSource.System);
        Assert.Equal(["O que são verticalizadas?"], Assert.Single(notifier.QuestionToasts));

        var file = Assert.Single(Directory.GetFiles(Path.Combine(root, "out"), "*.md"));
        var markdown = await File.ReadAllTextAsync(file);
        foreach (var heading in new[] { "## Contexto", "## Decisões", "## Ações", "## Dúvidas em aberto", "## Termos explicados", "## Perguntas sugeridas" })
        {
            Assert.Contains(heading, markdown);
        }

        Assert.Contains("- O que são verticalizadas?", markdown);
        Assert.Contains(notifier.Notifications, n => n.Message == file);

        await using var raw = new SqliteConnection($"Data Source={Path.Combine(root, "cue.db")}");
        raw.Open();
        using var command = raw.CreateCommand();
        command.CommandText = "SELECT summary_md, summary_path, summary_is_fallback FROM meetings WHERE id = $id";
        command.Parameters.AddWithValue("$id", meetingId.ToString());
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(markdown, reader.GetString(0));
        Assert.Equal(file, reader.GetString(1));
        Assert.Equal(0, reader.GetInt32(2));
    }
}
