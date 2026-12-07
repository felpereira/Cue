using System.Drawing;
using System.Windows.Forms;
using Cue.Application;

namespace Cue.Host;

/// <summary>The floating answer of question mode: always on top, large text, opens without taking the focus.</summary>
public sealed class AnswerForm : Form
{
    private readonly QuestionResponder responder;
    private readonly Label statusLine;
    private readonly Label questionLine;
    private readonly Label basisLine;
    private readonly RichTextBox answer;

    public AnswerForm(QuestionResponder responder)
    {
        this.responder = responder;

        Text = "Cue - modo pergunta";
        TopMost = true;
        ClientSize = new Size(620, 360);
        MinimumSize = new Size(320, 180);
        BackColor = SystemColors.Window;
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        // Near the top centre, where a webcam usually sits.
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + 8);

        statusLine = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 10, 0),
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
        };
        questionLine = new Label
        {
            Dock = DockStyle.Top,
            Height = 48,
            AutoEllipsis = true,
            Padding = new Padding(10, 2, 10, 2),
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = SystemColors.GrayText,
            UseMnemonic = false,
        };
        answer = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = SystemColors.Window,
            Font = new Font("Segoe UI", 16f),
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
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 10) };
        body.Controls.Add(answer);
        Controls.Add(body);
        Controls.Add(basisLine);
        Controls.Add(questionLine);
        Controls.Add(statusLine);
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        responder.Updated += OnUpdated;
        Render(responder.Current);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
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

    private void Render(AnswerSnapshot snapshot)
    {
        (statusLine.Text, statusLine.ForeColor) = snapshot.State switch
        {
            AnswerState.Preparing => ("Preparando os modelos...", Color.DarkOrange),
            AnswerState.Ready => ("● Pronto", Color.ForestGreen),
            AnswerState.Listening => ("● Ouvindo a pergunta...", Color.Crimson),
            AnswerState.Answering => ("● Escrevendo a resposta...", Color.SteelBlue),
            AnswerState.Unavailable => ("O Ollama não respondeu", Color.Crimson),
            _ => ("Modo pergunta desligado", SystemColors.GrayText),
        };
        questionLine.Text = snapshot.Question;
        if (basisLine.Text != snapshot.Basis)
        {
            basisLine.Text = snapshot.Basis;
            basisLine.Visible = snapshot.Basis.Length > 0;
            // As tall as its text, but never more than a third of the window: the answer comes first.
            basisLine.Height = Math.Min(
                basisLine.GetPreferredSize(new Size(ClientSize.Width, 0)).Height, ClientSize.Height / 3);
        }

        // Appending only what is new keeps the text from flickering while it is being read.
        var current = answer.Text;
        if (current == snapshot.Answer)
        {
            return;
        }

        if (current.Length > 0 && snapshot.Answer.StartsWith(current, StringComparison.Ordinal))
        {
            answer.AppendText(snapshot.Answer[current.Length..]);
        }
        else
        {
            answer.Text = snapshot.Answer;
        }
    }
}
