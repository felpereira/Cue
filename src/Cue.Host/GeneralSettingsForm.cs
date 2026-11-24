using System.Drawing;
using System.Windows.Forms;
using Cue.Domain;
using Cue.Infrastructure.Models;

namespace Cue.Host;

/// <summary>General options: record only (no questions) and the time between questions.</summary>
public sealed class GeneralSettingsForm : Form
{
    private readonly GeneralSettings settings;
    private readonly CheckBox generateQuestions = new()
    {
        Text = "Gerar perguntas durante a reunião",
        Dock = DockStyle.Top,
        Height = 28,
    };

    private readonly NumericUpDown interval = new()
    {
        Minimum = SuggestionInterval.MinSeconds,
        Maximum = SuggestionInterval.MaxSeconds,
        Increment = 30,
        Width = 90,
    };

    private readonly Label intervalLabel = new() { Text = "Tempo entre as perguntas (segundos):", AutoSize = true, Margin = new Padding(0, 6, 6, 0) };

    public GeneralSettingsForm(GeneralSettings settings, int defaultIntervalSeconds)
    {
        this.settings = settings;

        Text = "Cue - configurações gerais";
        ClientSize = new Size(440, 190);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(12);

        var save = new Button { Text = "Salvar", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Width = 90 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 36, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([cancel, save]);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += (_, _) => Save();

        var hint = new Label
        {
            Dock = DockStyle.Top,
            Height = 56,
            Text = "Desmarcado, o Cue só grava e transcreve (sem perguntas). O resumo ao final continua. "
                + $"Intervalo de {SuggestionInterval.MinSeconds} a {SuggestionInterval.MaxSeconds} segundos. Vale já na reunião em andamento.",
        };

        var row = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
        row.Controls.AddRange([intervalLabel, interval]);

        generateQuestions.Checked = settings.QuestionsEnabled;
        interval.Value = Math.Clamp(settings.IntervalSeconds ?? defaultIntervalSeconds, SuggestionInterval.MinSeconds, SuggestionInterval.MaxSeconds);
        generateQuestions.CheckedChanged += (_, _) => UpdateEnabled();
        UpdateEnabled();

        // Controls docked to the top stack in reverse order of adding.
        Controls.Add(buttons);
        Controls.Add(hint);
        Controls.Add(row);
        Controls.Add(generateQuestions);
    }

    private void UpdateEnabled()
    {
        interval.Enabled = generateQuestions.Checked;
        intervalLabel.Enabled = generateQuestions.Checked;
    }

    private void Save()
    {
        try
        {
            settings.Save(generateQuestions.Checked, (int)interval.Value);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Não foi possível salvar as configurações.", "Cue", MessageBoxButtons.OK, MessageBoxIcon.Error);
            DialogResult = DialogResult.None;
        }
    }
}
