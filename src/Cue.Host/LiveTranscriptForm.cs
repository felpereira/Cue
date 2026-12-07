using System.Drawing;
using System.Windows.Forms;
using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Microsoft.Extensions.Logging;

namespace Cue.Host;

/// <summary>Live window: draws what <see cref="LiveTranscriptView"/> hands over. Closing it drops everything it holds.</summary>
public sealed class LiveTranscriptForm : Form
{
    private readonly SessionFeed feed;
    private readonly MeetingSession session;
    private readonly IMeetingRepository repository;
    private readonly ILogger<LiveTranscriptForm> logger;
    private readonly TranscriptDisplayMode displayMode;
    private readonly RichTextBox transcript;
    private readonly Label statusLine;
    private readonly Label optionsLine;
    private readonly Label hearingLine;
    private readonly System.Windows.Forms.Timer hearingTimer = new() { Interval = 250 };
    private readonly ActiveOptions options;
    private readonly System.Windows.Forms.Timer optionsTimer = new() { Interval = 2000 };
    private readonly QuestionMode? questionMode;

    private LiveTranscriptView? view;
    private Guid viewMeetingId;
    private int generation;
    private string? loadError;

    public LiveTranscriptForm(
        SessionFeed feed,
        MeetingSession session,
        IMeetingRepository repository,
        ILogger<LiveTranscriptForm> logger,
        TranscriptDisplayMode displayMode,
        ActiveOptions options,
        QuestionMode? questionMode = null)
    {
        this.questionMode = questionMode;
        this.options = options;
        this.displayMode = displayMode;
        this.feed = feed;
        this.session = session;
        this.repository = repository;
        this.logger = logger;

        Text = "Cue - transcrição ao vivo";
        ClientSize = new Size(640, 480);
        StartPosition = FormStartPosition.CenterScreen;

        transcript = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BackColor = SystemColors.Window,
            Font = new Font("Segoe UI", 10f),
            DetectUrls = false,
            HideSelection = false,
        };
        statusLine = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0),
        };
        optionsLine = new Label
        {
            Dock = DockStyle.Top,
            Height = 44,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0),
            BackColor = SystemColors.Info,
            ForeColor = SystemColors.InfoText,
        };
        hearingLine = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 26,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 8, 0),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
        };
        ShowHearing();
        Controls.Add(transcript);
        Controls.Add(optionsLine);
        Controls.Add(hearingLine);
        Controls.Add(statusLine);
    }

    /// <summary>The "listening" indicator: green while the microphone or the system sound carried sound in the last moment.</summary>
    private void ShowHearing()
    {
        var capturing = feed.Status.State == CaptureState.Capturing;
        var window = TimeSpan.FromMilliseconds(1200);
        var me = capturing && feed.IsHearing(AudioSource.Me, window);
        var system = capturing && feed.IsHearing(AudioSource.System, window);

        if (me || system)
        {
            var origin = me && system ? "microfone e som do computador" : me ? "microfone" : "som do computador";
            hearingLine.Text = $"● Estou ouvindo ({origin})";
            hearingLine.ForeColor = Color.ForestGreen;
        }
        else
        {
            hearingLine.Text = capturing ? "○ Sem som no momento" : "○ Captura parada";
            hearingLine.ForeColor = SystemColors.GrayText;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        feed.SegmentAdded += OnSegmentAdded;
        feed.SegmentImproved += OnSegmentImproved;
        feed.QuestionAdded += OnQuestionAdded;
        feed.AnswerAdded += OnAnswerAdded;
        feed.StatusChanged += OnStatusChanged;
        ApplyStatus(feed.Status);
        // The general settings can change while the window is open, so refresh the options line now and then.
        optionsTimer.Tick += (_, _) => RefreshOptions();
        optionsTimer.Start();
        RefreshOptions();
        hearingTimer.Tick += (_, _) => ShowHearing();
        hearingTimer.Start();
    }

    private void RefreshOptions() =>
        optionsLine.Text = options.Describe(view?.SpeechCount ?? 0, view?.ImprovedCount ?? 0);

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        optionsTimer.Stop();
        optionsTimer.Dispose();
        hearingTimer.Stop();
        hearingTimer.Dispose();
        feed.SegmentAdded -= OnSegmentAdded;
        feed.SegmentImproved -= OnSegmentImproved;
        feed.QuestionAdded -= OnQuestionAdded;
        feed.AnswerAdded -= OnAnswerAdded;
        feed.StatusChanged -= OnStatusChanged;
        generation++;
        view = null;
        base.OnFormClosed(e);
    }

    private void OnSegmentAdded(TranscriptSegment segment) =>
        Post(() =>
        {
            if (view is not null && segment.MeetingId == viewMeetingId)
            {
                Render(view.Add(segment));
                RefreshOptions();
            }
        });

    private void OnSegmentImproved(TranscriptSegment segment) =>
        Post(() =>
        {
            if (view is not null && segment.MeetingId == viewMeetingId && view.Upgrade(segment))
            {
                Redraw(view);
                RefreshOptions();
            }
        });

    private void OnQuestionAdded(SuggestedQuestion question) =>
        Post(() =>
        {
            if (view is not null && question.MeetingId == viewMeetingId)
            {
                Render(view.Add(question));
            }
        });

    private void OnAnswerAdded(QuestionAnswer answer) =>
        Post(() =>
        {
            if (view is not null && answer.MeetingId == viewMeetingId)
            {
                Render(view.Add(answer));
            }
        });

    private void OnStatusChanged(CaptureStatus _) => Post(() => ApplyStatus(feed.Status));

    private void Post(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(() =>
            {
                if (!IsDisposed)
                {
                    action();
                }
            });
        }
        catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException)
        {
            // The window closed while the event was in flight.
        }
    }

    private void ApplyStatus(CaptureStatus status)
    {
        if (status.State == CaptureState.Capturing && session.Current is { } meeting && meeting.Id != viewMeetingId)
        {
            StartView(meeting, status);
        }

        statusLine.Text = loadError is null
            ? LiveTranscriptView.Describe(status)
            : $"{LiveTranscriptView.Describe(status)} | {loadError}";
    }

    private void StartView(Meeting meeting, CaptureStatus status)
    {
        generation++;
        loadError = null;
        viewMeetingId = meeting.Id;
        view = new LiveTranscriptView(
            meeting.StartedAt ?? status.MeetingStartedAt ?? DateTimeOffset.UtcNow,
            displayMode,
            () => questionMode?.IsOn == true);
        transcript.Clear();
        _ = LoadSnapshotAsync(meeting.Id, view, generation);
    }

    private async Task LoadSnapshotAsync(Guid meetingId, LiveTranscriptView target, int loadGeneration)
    {
        try
        {
            var (segments, questions, answers) = await Task.Run(async () =>
                (await repository.ListSegmentsAsync(meetingId, CancellationToken.None),
                 await repository.ListQuestionsAsync(meetingId, CancellationToken.None),
                 await repository.ListAnswersAsync(meetingId, CancellationToken.None)));
            Post(() =>
            {
                if (loadGeneration == generation)
                {
                    target.Load(segments, questions, answers);
                    Redraw(target);
                }
            });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The live window could not load the meeting history.");
            Post(() =>
            {
                if (loadGeneration == generation)
                {
                    loadError = "Não foi possível carregar o histórico";
                    ApplyStatus(feed.Status);
                }
            });
        }
    }

    private void Render(int index)
    {
        if (view is null || index < 0)
        {
            return;
        }

        if (index == view.Lines.Count - 1)
        {
            AppendLine(view.Lines[index]);
            transcript.ScrollToCaret();
        }
        else
        {
            Redraw(view);
        }
    }

    private void Redraw(LiveTranscriptView source)
    {
        transcript.SuspendLayout();
        transcript.Clear();
        foreach (var line in source.Lines)
        {
            AppendLine(line);
        }

        transcript.ResumeLayout();
        transcript.ScrollToCaret();
    }

    private void AppendLine(ViewLine line)
    {
        transcript.SelectionStart = transcript.TextLength;
        transcript.SelectionLength = 0;
        transcript.SelectionColor = line.Kind switch
        {
            ViewLineKind.Question => Color.SteelBlue,
            ViewLineKind.Answer => Color.DarkGreen,
            _ => SystemColors.WindowText,
        };
        transcript.SelectedText = line.Text + "\n";
    }
}
