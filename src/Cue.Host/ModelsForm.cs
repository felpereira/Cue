using System.Drawing;
using System.Windows.Forms;
using Cue.Infrastructure.Models;

namespace Cue.Host;

/// <summary>Lets the user pick, download and test the Whisper and the LLM profile (simple, medium or advanced).</summary>
public sealed class ModelsForm : Form
{
    private readonly ModelSettings settings;
    private readonly string modelsDirectory;
    private readonly Uri ollamaEndpoint;
    private readonly ComboBox whisper = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    private readonly ComboBox llm = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    private readonly Label whisperInfo = new() { Dock = DockStyle.Top, Height = 54 };
    private readonly Label llmInfo = new() { Dock = DockStyle.Top, Height = 40 };
    private readonly Label total = new() { Dock = DockStyle.Top, Height = 24 };
    private readonly Label status = new() { Dock = DockStyle.Top, Height = 40 };
    private readonly ProgressBar progressBar = new() { Dock = DockStyle.Top, Height = 18, Maximum = 100 };
    private readonly Button whisperDownload = new() { Text = "Baixar", Width = 90 };
    private readonly Button whisperTest = new() { Text = "Testar", Width = 90 };
    private readonly Button llmDownload = new() { Text = "Baixar", Width = 90 };
    private readonly Button llmTest = new() { Text = "Testar", Width = 90 };
    private readonly Button cancelOperation = new() { Text = "Parar", Width = 90, Visible = false };
    private readonly WhisperModelTools whisperTools = new();
    private CancellationTokenSource? operation;

    public ModelsForm(ModelSettings settings, string modelsDirectory, Uri ollamaEndpoint, bool captureActive)
    {
        this.settings = settings;
        this.modelsDirectory = modelsDirectory;
        this.ollamaEndpoint = ollamaEndpoint;

        Text = "Cue - configurar modelos";
        ClientSize = new Size(540, 520);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(12);

        var save = new Button { Text = "Salvar", DialogResult = DialogResult.OK, Width = 90 };
        var close = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Width = 90 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 36, FlowDirection = FlowDirection.RightToLeft };
        buttons.Controls.AddRange([close, save]);
        AcceptButton = save;
        CancelButton = close;
        save.Click += (_, _) => Save();

        var note = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            Text = captureActive
                ? "Há uma captura ativa. A troca vale depois de Sair e abrir o Cue de novo."
                : "A troca vale depois de Sair e abrir o Cue de novo.",
        };

        whisper.Items.AddRange(ModelCatalog.Whisper.Select(p => (object)p.Label).ToArray());
        llm.Items.AddRange(ModelCatalog.Llm.Select(p => (object)p.Label).ToArray());
        whisper.SelectedIndex = IndexOf(ModelCatalog.Whisper, settings.Whisper ?? ModelCatalog.DefaultWhisper.Tier, p => p.Tier);
        llm.SelectedIndex = IndexOf(ModelCatalog.Llm, settings.Llm ?? ModelCatalog.DefaultLlm.Tier, p => p.Tier);
        whisper.SelectedIndexChanged += (_, _) => RefreshInfo();
        llm.SelectedIndexChanged += (_, _) => RefreshInfo();

        whisperDownload.Click += async (_, _) => await RunAsync(DownloadWhisperAsync);
        whisperTest.Click += async (_, _) => await RunAsync(TestWhisperAsync);
        llmDownload.Click += async (_, _) => await RunAsync(DownloadLlmAsync);
        llmTest.Click += async (_, _) => await RunAsync(TestLlmAsync);
        cancelOperation.Click += (_, _) => operation?.Cancel();

        var whisperButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
        whisperButtons.Controls.AddRange([whisperDownload, whisperTest]);
        var llmButtons = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34 };
        llmButtons.Controls.AddRange([llmDownload, llmTest, cancelOperation]);

        // Controls docked to the top stack in reverse order of adding.
        Controls.Add(buttons);
        Controls.Add(note);
        Controls.Add(status);
        Controls.Add(progressBar);
        Controls.Add(total);
        Controls.Add(llmButtons);
        Controls.Add(llmInfo);
        Controls.Add(llm);
        Controls.Add(new Label { Text = "LLM (Ollama): perguntas, resumo e melhoria das falas", Dock = DockStyle.Top, Height = 22 });
        Controls.Add(whisperButtons);
        Controls.Add(whisperInfo);
        Controls.Add(whisper);
        Controls.Add(new Label { Text = "Whisper: transcrição", Dock = DockStyle.Top, Height = 22 });

        RefreshInfo();
    }

    private WhisperProfile SelectedWhisper => ModelCatalog.Whisper[whisper.SelectedIndex];

    private LlmProfile SelectedLlm => ModelCatalog.Llm[llm.SelectedIndex];

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        operation?.Cancel();
        base.OnFormClosing(e);
    }

    private static int IndexOf<T>(IReadOnlyList<T> items, ModelTier tier, Func<T, ModelTier> tierOf)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (tierOf(items[i]) == tier)
            {
                return i;
            }
        }

        return 0;
    }

    private void RefreshInfo()
    {
        var w = SelectedWhisper;
        var l = SelectedLlm;
        var installed = File.Exists(WhisperModelTools.PathFor(modelsDirectory, w));
        whisperInfo.Text = $"Arquivo: {w.FileName} (cerca de {w.RamGb:0.#} GB de RAM)\n"
            + (installed ? "Arquivo presente em " : "Ainda não baixado. Pasta: ") + modelsDirectory;
        llmInfo.Text = $"Modelo: {l.OllamaModel} (cerca de {l.RamGb:0.#} GB de RAM)\nO Ollama faz o download; ele precisa estar aberto.";
        var sum = ModelCatalog.TotalRamGb(w, l);
        total.Text = $"Total estimado: {sum:0.#} GB de {ModelCatalog.RamBudgetGb:0} GB livres.";
        total.ForeColor = sum <= ModelCatalog.RamBudgetGb ? SystemColors.ControlText : Color.Firebrick;
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        SetBusy(true);
        operation = new CancellationTokenSource();
        try
        {
            await action(operation.Token);
        }
        catch (OperationCanceledException)
        {
            SetStatus("Cancelado.", ok: false);
        }
        catch (InvalidOperationException exception)
        {
            SetStatus(exception.Message, ok: false);
        }
        catch (Exception)
        {
            SetStatus("Algo deu errado. Veja o log em %LOCALAPPDATA%\\Cue\\logs.", ok: false);
        }
        finally
        {
            operation.Dispose();
            operation = null;
            if (!IsDisposed)
            {
                SetBusy(false);
                RefreshInfo();
            }
        }
    }

    private async Task DownloadWhisperAsync(CancellationToken cancellationToken)
    {
        var profile = SelectedWhisper;
        var confirm = MessageBox.Show(
            this,
            $"Baixar {profile.FileName} da internet (huggingface.co)? É a única conexão externa que o Cue faz, e só quando você pede.",
            "Cue",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Question);
        if (confirm != DialogResult.OK)
        {
            return;
        }

        cancelOperation.Visible = true;
        var progress = new Progress<(long Done, long? Total)>(p =>
        {
            progressBar.Value = p.Total is > 0 ? (int)Math.Clamp(p.Done * 100 / p.Total.Value, 0, 100) : 0;
            status.ForeColor = SystemColors.ControlText;
            status.Text = $"Baixando {profile.FileName}: {p.Done / 1_048_576} MB" + (p.Total is > 0 ? $" de {p.Total.Value / 1_048_576} MB" : string.Empty);
        });
        await whisperTools.DownloadAsync(profile, modelsDirectory, progress, cancellationToken);
        SetStatus($"{profile.FileName} baixado.", ok: true);
    }

    private async Task TestWhisperAsync(CancellationToken cancellationToken)
    {
        SetStatus("Testando o Whisper...", ok: null);
        var problem = await whisperTools.CheckAsync(SelectedWhisper, modelsDirectory, cancellationToken);
        SetStatus(problem ?? $"Whisper pronto: {SelectedWhisper.FileName} carregou.", ok: problem is null);
    }

    private async Task DownloadLlmAsync(CancellationToken cancellationToken)
    {
        var profile = SelectedLlm;
        cancelOperation.Visible = true;
        using var tools = new OllamaModelTools(ollamaEndpoint);
        var progress = new Progress<(string Status, double? Percent)>(p =>
        {
            progressBar.Value = p.Percent is { } percent ? (int)percent : 0;
            status.ForeColor = SystemColors.ControlText;
            status.Text = $"{profile.OllamaModel}: {p.Status}" + (p.Percent is { } value ? $" ({value:0}%)" : string.Empty);
        });
        await tools.PullAsync(profile.OllamaModel, progress, cancellationToken);
        SetStatus($"{profile.OllamaModel} baixado pelo Ollama.", ok: true);
    }

    private async Task TestLlmAsync(CancellationToken cancellationToken)
    {
        SetStatus("Testando o Ollama...", ok: null);
        using var tools = new OllamaModelTools(ollamaEndpoint);
        var problem = await tools.CheckAsync(SelectedLlm.OllamaModel, cancellationToken);
        SetStatus(problem ?? $"Ollama online e {SelectedLlm.OllamaModel} disponível.", ok: problem is null);
    }

    private void SetBusy(bool busy)
    {
        whisperDownload.Enabled = !busy;
        whisperTest.Enabled = !busy;
        llmDownload.Enabled = !busy;
        llmTest.Enabled = !busy;
        whisper.Enabled = !busy;
        llm.Enabled = !busy;
        cancelOperation.Visible = busy && cancelOperation.Visible;
        if (!busy)
        {
            cancelOperation.Visible = false;
            progressBar.Value = 0;
        }
    }

    private void SetStatus(string text, bool? ok)
    {
        status.Text = text;
        status.ForeColor = ok switch
        {
            true => Color.ForestGreen,
            false => Color.Firebrick,
            null => SystemColors.ControlText,
        };
    }

    private void Save()
    {
        try
        {
            settings.Save(SelectedWhisper.Tier, SelectedLlm.Tier);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Não foi possível salvar a escolha dos modelos.", "Cue", MessageBoxButtons.OK, MessageBoxIcon.Error);
            DialogResult = DialogResult.None;
        }
    }
}
