using System.Drawing;
using System.Windows.Forms;
using Cue.Infrastructure.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Cue.Host;

/// <summary>Lets the user pick the microphone and see its level before saving.</summary>
public sealed class MicrophoneForm : Form
{
    private const string DefaultLabel = "Padrão do Windows";

    private readonly MicrophoneSettings settings;
    private readonly ComboBox devices = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    private readonly ProgressBar level = new() { Dock = DockStyle.Top, Height = 20, Maximum = 100 };
    private readonly Label hint = new() { Dock = DockStyle.Top, Height = 40 };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 80 };
    private readonly bool captureActive;

    private IReadOnlyList<MicrophoneInfo> microphones = [];
    private WasapiCapture? probe;
    private MMDevice? probeDevice;

    public MicrophoneForm(MicrophoneSettings settings, bool captureActive)
    {
        this.settings = settings;
        this.captureActive = captureActive;

        Text = "Cue - configurar microfone";
        ClientSize = new Size(440, 230);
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

        hint.Text = "Fale no microfone: a barra deve se mexer. Se não mexer, escolha outro dispositivo.";

        // Controls docked to the top stack in reverse order of adding.
        Controls.Add(buttons);
        Controls.Add(hint);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(level);
        Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        Controls.Add(devices);
        Controls.Add(new Label { Text = "Microfone usado para a sua voz:", Dock = DockStyle.Top, Height = 22 });

        devices.SelectedIndexChanged += (_, _) => StartProbe();
        timer.Tick += (_, _) => UpdateLevel();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            microphones = AudioDevices.ListMicrophones();
        }
        catch (Exception)
        {
            microphones = [];
        }

        devices.Items.Add(DefaultLabel);
        devices.Items.AddRange(microphones.Select(m => (object)m.Name).ToArray());
        var savedId = settings.DeviceId;
        var index = savedId is null ? -1 : microphones.ToList().FindIndex(m => m.Id == savedId);
        devices.SelectedIndex = index >= 0 ? index + 1 : 0;
        if (microphones.Count == 0)
        {
            hint.Text = "Nenhum microfone ativo foi encontrado. Conecte um e abra esta tela de novo.";
        }
        else if (captureActive)
        {
            hint.Text += " A troca vale a partir da próxima captura.";
        }

        timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Stop();
        StopProbe();
        base.OnFormClosed(e);
    }

    private string? SelectedId => devices.SelectedIndex > 0 ? microphones[devices.SelectedIndex - 1].Id : null;

    private void Save()
    {
        try
        {
            settings.Save(SelectedId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Não foi possível salvar a escolha do microfone.", "Cue", MessageBoxButtons.OK, MessageBoxIcon.Error);
            DialogResult = DialogResult.None;
        }
    }

    private void StartProbe()
    {
        StopProbe();
        level.Value = 0;
        try
        {
            probeDevice = AudioDevices.OpenMicrophone(SelectedId);
            probe = new WasapiCapture(probeDevice);
            probe.DataAvailable += (_, _) => { };
            probe.StartRecording();
        }
        catch (Exception)
        {
            StopProbe();
            hint.Text = "Não foi possível abrir este microfone.";
        }
    }

    private void StopProbe()
    {
        try
        {
            probe?.StopRecording();
        }
        catch (Exception)
        {
            // The device may already be gone.
        }

        probe?.Dispose();
        probeDevice?.Dispose();
        probe = null;
        probeDevice = null;
    }

    private void UpdateLevel()
    {
        try
        {
            level.Value = probeDevice is null ? 0 : Math.Clamp((int)(probeDevice.AudioMeterInformation.MasterPeakValue * 100), 0, 100);
        }
        catch (Exception)
        {
            level.Value = 0;
        }
    }
}
