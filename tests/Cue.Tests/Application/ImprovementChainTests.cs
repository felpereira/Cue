using Cue.Application;
using Cue.Domain;

namespace Cue.Tests.Application;

public class ImprovementChainTests
{
    private static readonly Guid MeetingId = Guid.NewGuid();

    private static TranscriptSegment Raw(AudioSource source, int seconds, string text) =>
        new(MeetingId, source, TimeSpan.FromSeconds(seconds), text);

    private static string Corrected(string user)
    {
        const string marker = "Fala a corrigir: ";
        var line = user.Split('\n').FirstOrDefault(l => l.StartsWith(marker, StringComparison.Ordinal));
        return "[melhorada] " + (line is null ? user : line[marker.Length..].TrimEnd('\r'));
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 150 && !condition(); attempt++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition(), "the condition was not met in time");
    }

    private sealed class Rig
    {
        public InMemoryRepository Repository { get; } = new();
        public SessionFeed Feed { get; } = new();
        public List<TranscriptSegment> Published { get; } = new();
        public FakeLlm Llm { get; }
        public ImprovementChain Chain { get; }

        public Rig(FakeLlm? llm = null)
        {
            Llm = llm ?? new FakeLlm((_, user) => Corrected(user));
            Feed.SegmentImproved += segment =>
            {
                lock (Published)
                {
                    Published.Add(segment);
                }
            };
            Chain = new ImprovementChain(
                new SegmentImprover(Llm, new ListLogger<SegmentImprover>()),
                Repository,
                Feed,
                new ListLogger<ImprovementChain>());
        }

        public void Persist(TranscriptSegment raw)
        {
            Repository.Segments.Add(raw);
            Chain.Add(raw);
        }

        public TranscriptSegment Stored(AudioSource source, int seconds)
        {
            lock (Repository.Segments)
            {
                return Repository.Segments.Single(s => s.Source == source && s.StartOffset == TimeSpan.FromSeconds(seconds));
            }
        }
    }

    [Fact]
    public async Task ImprovesAnUtteranceOnlyWhenTheNextOneArrives()
    {
        var rig = new Rig();
        rig.Persist(Raw(AudioSource.System, 1, "um"));

        await Task.Delay(150);
        Assert.Empty(rig.Llm.Requests);
        Assert.False(rig.Stored(AudioSource.System, 1).IsImproved);

        rig.Persist(Raw(AudioSource.Me, 5, "dois"));
        await WaitForAsync(() => rig.Stored(AudioSource.System, 1).IsImproved);

        var request = Assert.Single(rig.Llm.Requests);
        Assert.Contains("Fala a corrigir: um", request.User);
        Assert.Contains("Fala seguinte (só contexto): dois", request.User);
        Assert.DoesNotContain("Fala anterior", request.User);
        Assert.False(rig.Stored(AudioSource.Me, 5).IsImproved);
    }

    [Fact]
    public async Task ImprovedTextReplacesTheStoredSegmentAndIsPublished()
    {
        var rig = new Rig();
        rig.Persist(Raw(AudioSource.System, 1, "um"));
        rig.Persist(Raw(AudioSource.System, 5, "dois"));

        await WaitForAsync(() => rig.Stored(AudioSource.System, 1).IsImproved);

        var stored = rig.Stored(AudioSource.System, 1);
        Assert.Equal("[melhorada] um", stored.Text);
        var published = Assert.Single(rig.Published);
        Assert.Equal(stored, published);
    }

    [Fact]
    public async Task ContextFollowsArrivalOrderAcrossBothSourcesAndUsesThePreviousImprovedText()
    {
        var rig = new Rig();
        rig.Persist(Raw(AudioSource.System, 1, "um"));
        rig.Persist(Raw(AudioSource.Me, 5, "dois"));
        rig.Persist(Raw(AudioSource.System, 9, "três"));

        await WaitForAsync(() => rig.Llm.Requests.Count == 2);

        var second = rig.Llm.Requests[1].User;
        Assert.Contains("Fala anterior (já corrigida, só contexto): [melhorada] um", second);
        Assert.Contains("Fala a corrigir: dois", second);
        Assert.Contains("Fala seguinte (só contexto): três", second);
    }

    [Fact]
    public async Task FlushImprovesThePendingUtteranceWithoutAFollowingOne()
    {
        var rig = new Rig();
        rig.Persist(Raw(AudioSource.System, 1, "um"));
        rig.Persist(Raw(AudioSource.System, 5, "dois"));

        await rig.Chain.FlushAsync(CancellationToken.None);

        var last = rig.Llm.Requests[^1].User;
        Assert.Contains("Fala a corrigir: dois", last);
        Assert.Contains("Fala anterior (já corrigida, só contexto): [melhorada] um", last);
        Assert.DoesNotContain("Fala seguinte", last);
        Assert.True(rig.Stored(AudioSource.System, 1).IsImproved);
        Assert.Equal("[melhorada] dois", rig.Stored(AudioSource.System, 5).Text);
    }

    [Fact]
    public async Task FailedImprovementKeepsTheRawSegment()
    {
        var rig = new Rig(FakeLlm.Offline());
        rig.Persist(Raw(AudioSource.System, 1, "um"));
        rig.Persist(Raw(AudioSource.System, 5, "dois"));

        await rig.Chain.FlushAsync(CancellationToken.None);

        Assert.All(rig.Repository.Segments, s => Assert.False(s.IsImproved));
        Assert.Equal(["um", "dois"], rig.Repository.Segments.Select(s => s.Text));
        Assert.Empty(rig.Published);
    }

    [Fact]
    public async Task CompletingImprovesTheLastUtteranceAndLaterFlushesReturnAtOnce()
    {
        var rig = new Rig();
        rig.Persist(Raw(AudioSource.Me, 1, "único"));

        await rig.Chain.CompleteAsync();

        Assert.Equal("[melhorada] único", rig.Stored(AudioSource.Me, 1).Text);
        await rig.Chain.FlushAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
    }
}
