using System.Threading.Channels;
using Cue.Application.Audio;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Application;

/// <summary>Transcribes utterances per source in order and persists the resulting segments.</summary>
public sealed class TranscriptionPipeline
{
    private const int QueueCapacity = 8;

    private readonly Guid meetingId;
    private readonly ITranscriber transcriber;
    private readonly IMeetingRepository repository;
    private readonly ILogger<TranscriptionPipeline> logger;
    private readonly SessionFeed? feed;
    private readonly ImprovementChain? chain;
    private readonly Dictionary<AudioSource, Channel<Utterance>> queues = new();
    private readonly List<Task> consumers = new();
    private readonly Func<CancellationToken, Task>? waitForTurn;

    /// <param name="waitForTurn">Awaited before each transcription, so a question being heard goes first.</param>
    public TranscriptionPipeline(
        Guid meetingId,
        ITranscriber transcriber,
        IMeetingRepository repository,
        ILogger<TranscriptionPipeline> logger,
        SessionFeed? feed = null,
        ImprovementChain? chain = null,
        Func<CancellationToken, Task>? waitForTurn = null)
    {
        this.waitForTurn = waitForTurn;
        this.chain = chain;
        this.meetingId = meetingId;
        this.transcriber = transcriber;
        this.repository = repository;
        this.logger = logger;
        this.feed = feed;
    }

    public void Start()
    {
        foreach (var source in Enum.GetValues<AudioSource>())
        {
            var queue = Channel.CreateBounded<Utterance>(new BoundedChannelOptions(QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            });
            queues[source] = queue;
            consumers.Add(Task.Run(() => ConsumeAsync(source, queue.Reader)));
        }
    }

    public void Enqueue(AudioSource source, Utterance utterance)
    {
        if (!queues[source].Writer.TryWrite(utterance))
        {
            logger.LogWarning("Transcription queue for {Source} rejected an utterance.", source);
        }
    }

    public async Task CompleteAsync()
    {
        foreach (var queue in queues.Values)
        {
            queue.Writer.TryComplete();
        }

        await Task.WhenAll(consumers);
        if (chain is not null)
        {
            await chain.CompleteAsync();
        }
    }

    private async Task ConsumeAsync(AudioSource source, ChannelReader<Utterance> reader)
    {
        await foreach (var utterance in reader.ReadAllAsync())
        {
            try
            {
                if (waitForTurn is not null)
                {
                    await waitForTurn(CancellationToken.None);
                }

                var text = TranscriptionNoise.StripAnnotations(await transcriber.TranscribeAsync(utterance.Samples, CancellationToken.None));
                if (string.IsNullOrWhiteSpace(text) || TranscriptionNoise.IsNoise(text))
                {
                    continue;
                }

                var segment = new TranscriptSegment(meetingId, source, utterance.StartOffset, text);
                await repository.AppendSegmentAsync(segment, CancellationToken.None);
                feed?.PublishSegment(segment);
                chain?.Add(segment);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to transcribe or persist a {Source} utterance.", source);
                feed?.PublishWarning($"Falha ao transcrever {source}");
            }
        }
    }
}
