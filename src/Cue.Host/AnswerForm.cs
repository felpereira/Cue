using System.Drawing;
using System.Windows.Forms;
using Cue.Application;

namespace Cue.Host;

/// <summary>
/// The floating answer of question mode: always on top, large text, opens without taking the focus and is never
/// activated by a click, so the button does not take the keyboard from the meeting. It shows the end of what is being
/// heard, the question found in it, the answer (grey while it still belongs to an earlier question) and, under it, the
/// lines of the resume it came from or the hint for what only the participant can say.
/// </summary>
public sealed class AnswerForm : Form
{
    private const int WsExNoActivate = 0x08000000;
    private const float AnswerSize = 16f;
    private const float HintSize = 12f;

    private readonly QuestionResponder responder;
    private readonly Func<string>? profileStatus;
    private readonly Label statusLine;
    private readonly Button answerNow;
    private readonly Label heardLine;
    private readonly Label questionLine;
    private readonly Label basisLine;
    private readonly Label profileLine;
    private readonly RichTextBox answer;
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 1000 };

    private AnswerSnapshot shown = AnswerSnapshot.Off;
    private DateTime? preparingSince;
    private bool showingHint;
    private int ticks;

    /// <param name="profileStatus">Says which resume is in use. Read away from the window thread, every few seconds.</param>
    public AnswerForm(QuestionResponder responder, Func<string>? profileStatus = null)
    {
        this.responder = responder;
        this.profileStatus = profileStatus;

        Text = "Cue - modo pergunta";
        TopMost = true;
        ClientSize = new Size(620, 400);
        MinimumSize = new Size(360, 220);
        BackColor = SystemColors.Window;
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        // Near the top centre, where a webcam usually sits.
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + 8);

        statusLine = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 10, 0),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
        };
        answerNow = new Button
        {
            Dock = DockStyle.Right,
            Width = 120,
            Text = "Responder agora",
            Enabled = false,
            TabStop = false,
            FlatStyle = FlatStyle.System,
        };
        answerNow.Click += (_, _) => responder.AnswerNow();
        var header = new Panel { Dock = DockStyle.Top, Height = 28, Padding = new Padding(0, 1, 6, 1) };
        header.Controls.Add(statusLine);
        header.Controls.Add(answerNow);

        // The end of what was heard is what matters, so this line grows instead of cutting its end.
        heardLine = new Label
        {
            Dock = DockStyle.Top,
            Visible = false,
            Padding = new Padding(10, 2, 10, 2),
            Font = new Font("Segoe UI", 9f, FontStyle.Italic),
            ForeColor = SystemColors.GrayText,
            UseMnemonic = false,
        };
        questionLine = new Label
        {
            Dock = DockStyle.Top,
            Height = 48,
            AutoEllipsis = true,
            Padding = new Padding(10, 2, 10, 2),
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = SystemColors.ControlText,
            UseMnemonic = false,
        };
        answer = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Window,
            Font = new Font("Segoe UI", AnswerSize),
            DetectUrls = false,
            TabStop = false,
        };

        // The participant's own lines behind the answer, to check what is about to be read.
        basisLine = new Label
        {
            Dock = DockStyle.Bottom,
            Visible = false,
            AutoEllipsis = true,
            Padding = new Padding(10, 4, 10, 6),
            Font = new Font("Segoe UI", 9f),
            BackColor = SystemColors.Control,
            ForeColor = SystemColors.ControlText,
            UseMnemonic = false,
        };
        profileLine = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 20,
            AutoEllipsis = true,
            Padding = new Padding(10, 2, 10, 2),
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = SystemColors.GrayText,
            UseMnemonic = false,
        };
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 10) };
        body.Controls.Add(answer);

        // Docked in the reverse of the order they are added: the header first, the answer last.
        Controls.Add(body);
        Controls.Add(basisLine);
        Controls.Add(profileLine);
        Controls.Add(questionLine);
        Controls.Add(heardLine);
        Controls.Add(header);
        clock.Tick += async (_, _) => await OnTickAsync();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate;
            return parameters;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        responder.Updated += OnUpdated;
        Render(responder.Current);
        clock.Start();
        _ = RefreshProfileAsync();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        clock.Stop();
        clock.Dispose();
        responder.Updated -= OnUpdated;
        base.OnFormClosed(e);
    }

    private void OnUpdated(AnswerSnapshot snapshot)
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
                    Render(snapshot);
                }
            });
        }
        catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException)
        {
            // The window closed while the update was in flight.
        }
    }

    private async Task OnTickAsync()
    {
        ShowStatus();
        if (++ticks % 3 == 0)
        {
            await RefreshProfileAsync();
        }
    }

    private async Task RefreshProfileAsync()
    {
        if (profileStatus is null)
        {
            return;
        }

        try
        {
            var text = await Task.Run(profileStatus);
            if (!IsDisposed)
            {
                profileLine.Text = text;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The files were busy: the next reading will do.
        }
    }

    private void ShowStatus()
    {
        var waited = preparingSince is { } since ? (int)(DateTime.UtcNow - since).TotalSeconds : 0;
        (statusLine.Text, statusLine.ForeColor) = shown.State switch
        {
            AnswerState.Preparing => ($"Preparando os modelos... {waited} s", Color.DarkOrange),
            AnswerState.Ready => ("● Pronto", Color.ForestGreen),
            AnswerState.Listening => ("● Ouvindo a pergunta...", Color.Crimson),
            AnswerState.Waiting => ("● Ouvindo, sem pergunta", SystemColors.GrayText),
            AnswerState.Answering => ("● Escrevendo a resposta...", Color.SteelBlue),
            AnswerState.Unavailable => ("O Ollama não respondeu", Color.Crimson),
            _ => ("Modo pergunta desligado", SystemColors.GrayText),
        };
    }

    private void Render(AnswerSnapshot snapshot)
    {
        shown = snapshot;
        preparingSince = snapshot.State == AnswerState.Preparing ? preparingSince ?? DateTime.UtcNow : null;
        ShowStatus();
        answerNow.Enabled = snapshot.Heard.Length > 0 && snapshot.State is not (AnswerState.Off or AnswerState.Preparing);

        SetLine(heardLine, snapshot.Heard.Length > 0 ? "Ouvindo: " + snapshot.Heard : string.Empty, maxHeight: 54);
        questionLine.Text = snapshot.Question.Length > 0 ? "Pergunta: " + snapshot.Question : string.Empty;

        // With no answer the window says why, in grey and smaller: the hint of what to do, or that nothing was asked.
        var hint = snapshot.Answer.Length > 0 ? string.Empty
            : snapshot.Basis.Length > 0 ? snapshot.Basis
            : snapshot.State == AnswerState.Waiting ? "Nada do que foi dito parece uma pergunta. Se havia uma, clique em Responder agora."
            : string.Empty;
        SetLine(basisLine, snapshot.Answer.Length > 0 ? snapshot.Basis : string.Empty, maxHeight: ClientSize.Height / 3);

        if (hint.Length > 0)
        {
            ShowHint(hint);
            return;
        }

        ShowAnswer(snapshot.Answer, snapshot.Stale);
    }

    private void ShowHint(string text)
    {
        if (!showingHint)
        {
            showingHint = true;
            answer.Clear();
            answer.Font = new Font("Segoe UI", HintSize);
            answer.ForeColor = SystemColors.GrayText;
        }

        if (answer.Text != text)
        {
            answer.Text = text;
        }
    }

    private void ShowAnswer(string text, bool stale)
    {
        if (showingHint)
        {
            showingHint = false;
            answer.Clear();
            answer.Font = new Font("Segoe UI", AnswerSize);
        }

        var color = stale ? SystemColors.GrayText : SystemColors.WindowText;
        var current = answer.Text;

        // Appending only what is new keeps the text from flickering while it is being read.
        if (current.Length > 0 && text.Length > current.Length && text.StartsWith(current, StringComparison.Ordinal))
        {
            answer.AppendText(text[current.Length..]);
        }
        else if (current != text)
        {
            answer.Text = text;
        }

        if (answer.ForeColor != color || answer.SelectionColor != color)
        {
            answer.ForeColor = color;
            answer.SelectAll();
            answer.SelectionColor = color;
            answer.Select(0, 0);
        }
    }

    /// <summary>As tall as its text, but never above <paramref name="maxHeight"/>: the answer comes first.</summary>
    private void SetLine(Label line, string text, int maxHeight)
    {
        if (line.Text == text && line.Visible == text.Length > 0)
        {
            return;
        }

        line.Text = text;
        line.Visible = text.Length > 0;
        line.Height = Math.Min(line.GetPreferredSize(new Size(Math.Max(1, ClientSize.Width), 0)).Height, Math.Max(24, maxHeight));
    }
}
