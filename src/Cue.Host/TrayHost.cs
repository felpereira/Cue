using System.Drawing;
using System.Windows.Forms;
using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Cue.Infrastructure.Audio;
using Cue.Infrastructure.Contexts;
using Cue.Infrastructure.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cue.Host;

/// <summary>Tray icon and menu. The icon is red while a capture is active, gray otherwise.</summary>
public sealed class TrayHost : IHostedService, ICaptureIndicator
{
    private readonly IServiceProvider services;
    private readonly IHostApplicationLifetime lifetime;
    private readonly ILogger<TrayHost> logger;
    private readonly ManualResetEventSlim uiReady = new();

    private Thread? uiThread;
    private Control? marshal;
    private NotifyIcon? trayIcon;
    private ToolStripMenuItem? startItem;
    private ToolStripMenuItem? stopItem;
    private Icon? idleIcon;
    private Icon? activeIcon;
    private LiveTranscriptForm? liveForm;
    private ToolStripMenuItem? questionItem;
    private AnswerForm? answerForm;

    public TrayHost(IServiceProvider services, IHostApplicationLifetime lifetime, ILogger<TrayHost> logger)
    {
        this.services = services;
        this.lifetime = lifetime;
        this.logger = logger;
    }

    private MeetingSession Session => services.GetRequiredService<MeetingSession>();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        uiThread = new Thread(RunUi) { IsBackground = true, Name = "Cue tray" };
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.Start();
        uiReady.Wait(cancellationToken);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Session.StopAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to stop the session during shutdown.");
        }

        RunOnUi(() =>
        {
            answerForm?.Dispose();
            liveForm?.Dispose();
            trayIcon!.Visible = false;
            trayIcon.Dispose();
            System.Windows.Forms.Application.ExitThread();
        });
    }

    public void SetActive(bool isActive) =>
        RunOnUi(() =>
        {
            trayIcon!.Icon = isActive ? activeIcon : idleIcon;
            trayIcon.Text = isActive ? "Cue: capturando" : "Cue: parado";
            startItem!.Enabled = !isActive;
            stopItem!.Enabled = isActive;
        });

    private void RunUi()
    {
        try
        {
            BuildUi();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The tray UI could not start; the process keeps running without it.");
            uiReady.Set();
            return;
        }

        System.Windows.Forms.Application.Run();
    }

    private void BuildUi()
    {
        idleIcon = CreateIcon(Color.Gray);
        activeIcon = CreateIcon(Color.Red);
        marshal = new Control();
        _ = marshal.Handle;

        startItem = new ToolStripMenuItem("Iniciar captura", null, (_, _) => Fire(StartCaptureAsync));
        stopItem = new ToolStripMenuItem("Parar captura", null, (_, _) => Fire(StopCaptureAsync)) { Enabled = false };
        var liveItem = new ToolStripMenuItem("Ver transcrição ao vivo", null, (_, _) => ShowLiveTranscript());
        var micItem = new ToolStripMenuItem("Configurar microfone...", null, (_, _) => ShowMicrophoneSettings());
        var modelsItem = new ToolStripMenuItem("Configurar modelos...", null, (_, _) => ShowModelSettings());
        var summariesItem = new ToolStripMenuItem("Abrir pasta dos resumos", null,
            (_, _) => OpenFolder(services.GetRequiredService<FolderShortcuts>().Summaries));
        var promptsItem = new ToolStripMenuItem("Abrir pasta dos prompts", null,
            (_, _) => OpenFolder(services.GetRequiredService<FolderShortcuts>().Prompts));
        var generalItem = new ToolStripMenuItem("Configurações gerais...", null, (_, _) => ShowGeneralSettings());
        var contextItem = new ToolStripMenuItem("Contexto da reunião");
        contextItem.DropDownOpening += (_, _) => FillContextMenu(contextItem);
        contextItem.DropDownItems.Add(new ToolStripMenuItem("(carregando)") { Enabled = false });
        var profileItem = new ToolStripMenuItem("Currículo");
        profileItem.DropDownOpening += (_, _) => FillProfileMenu(profileItem);
        profileItem.DropDownItems.Add(new ToolStripMenuItem("(carregando)") { Enabled = false });
        var exitItem = new ToolStripMenuItem("Sair", null, (_, _) => Fire(ExitAsync));
        questionItem = new ToolStripMenuItem("Modo pergunta", null, (_, _) => Fire(ToggleQuestionModeAsync));
        services.GetRequiredService<QuestionMode>().Changed += isOn => RunOnUi(() => ShowQuestionMode(isOn));
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([startItem, stopItem, questionItem, liveItem, new ToolStripSeparator(), contextItem, profileItem, summariesItem, promptsItem,
            new ToolStripSeparator(), micItem, modelsItem, generalItem, new ToolStripSeparator(), exitItem]);

        trayIcon = new NotifyIcon { Icon = idleIcon, Text = "Cue: parado", ContextMenuStrip = menu, Visible = true };
        uiReady.Set();
    }

    private void RunOnUi(Action action)
    {
        if (marshal is null || !marshal.IsHandleCreated)
        {
            return;
        }

        marshal.BeginInvoke(action);
    }

    private async void Fire(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Tray command failed.");
        }
    }

    /// <summary>Turning the mode on also starts the capture, so one click is enough.</summary>
    private async Task ToggleQuestionModeAsync()
    {
        var mode = services.GetRequiredService<QuestionMode>();
        if (mode.IsOn)
        {
            mode.TurnOff();
            return;
        }

        if (!Session.IsActive && (await Session.StartAsync(CancellationToken.None)).Count > 0)
        {
            // The session already told why the capture did not start.
            return;
        }

        mode.TurnOn();
    }

    private void ShowQuestionMode(bool isOn)
    {
        try
        {
            var mode = services.GetRequiredService<QuestionMode>();
            // The state may have changed again before this ran.
            if (mode.IsOn != isOn)
            {
                return;
            }

            questionItem!.Checked = isOn;
            if (!isOn)
            {
                answerForm?.Close();
                answerForm = null;
                return;
            }

            if (answerForm is not { IsDisposed: false })
            {
                answerForm = new AnswerForm(
                    services.GetRequiredService<QuestionResponder>(),
                    () => services.GetRequiredService<ContextualProfileSource>().Describe());
                // Closing the window turns the mode off.
                answerForm.FormClosed += (_, _) => mode.TurnOff();
            }

            answerForm.Show();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The answer window could not open.");
        }
    }

    private void ShowLiveTranscript()
    {
        try
        {
            if (liveForm is { IsDisposed: false })
            {
                if (liveForm.WindowState == FormWindowState.Minimized)
                {
                    liveForm.WindowState = FormWindowState.Normal;
                }

                liveForm.Show();
                liveForm.Activate();
                return;
            }

            liveForm = new LiveTranscriptForm(
                services.GetRequiredService<SessionFeed>(),
                Session,
                services.GetRequiredService<IMeetingRepository>(),
                services.GetRequiredService<ILogger<LiveTranscriptForm>>(),
                services.GetRequiredService<LiveWindowOptions>().Display,
                services.GetRequiredService<ActiveOptions>(),
                services.GetRequiredService<QuestionMode>());
            liveForm.Show();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The live transcript window could not open.");
        }
    }

    private void ShowMicrophoneSettings()
    {
        try
        {
            using var form = new MicrophoneForm(services.GetRequiredService<MicrophoneSettings>(), Session.IsActive);
            form.ShowDialog();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The microphone window could not open.");
        }
    }

    /// <summary>Rebuilt at each opening, so a .md file dropped in the folder shows up without restarting.</summary>
    private void FillContextMenu(ToolStripMenuItem menu)
    {
        try
        {
            var contexts = services.GetRequiredService<MeetingContexts>();
            var settings = services.GetRequiredService<GeneralSettings>();
            var available = contexts.List();
            var current = available.Any(c => c.Id == settings.ContextId) ? settings.ContextId : null;

            menu.DropDownItems.Clear();
            menu.DropDownItems.Add(new ToolStripMenuItem("Nenhum", null, (_, _) => ChooseContext(settings, null)) { Checked = current is null });
            foreach (var context in available)
            {
                var id = context.Id;
                menu.DropDownItems.Add(new ToolStripMenuItem(context.Title, null, (_, _) => ChooseContext(settings, id)) { Checked = id == current });
            }

            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Novo contexto...", null, (_, _) => CreateContext(contexts)));
            menu.DropDownItems.Add(new ToolStripMenuItem("Abrir pasta dos contextos", null, (_, _) => OpenFolder(contexts.Folder)));
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The context menu could not be built.");
        }
    }

    /// <summary>The resume for question mode, apart from the meeting context: only files that have one are listed.</summary>
    private void FillProfileMenu(ToolStripMenuItem menu)
    {
        try
        {
            var contexts = services.GetRequiredService<MeetingContexts>();
            var settings = services.GetRequiredService<GeneralSettings>();
            var withProfile = contexts.List().Where(context => context.HasProfile).ToList();
            var chosen = withProfile.Any(context => context.Id == settings.ProfileId) ? settings.ProfileId : null;

            menu.DropDownItems.Clear();
            menu.DropDownItems.Add(
                new ToolStripMenuItem("Do contexto da reunião", null, (_, _) => ChooseProfile(settings, null)) { Checked = chosen is null });
            foreach (var context in withProfile)
            {
                var id = context.Id;
                menu.DropDownItems.Add(
                    new ToolStripMenuItem(context.Title, null, (_, _) => ChooseProfile(settings, id)) { Checked = id == chosen });
            }

            if (withProfile.Count == 0)
            {
                menu.DropDownItems.Add(new ToolStripMenuItem("(nenhum arquivo tem currículo ainda)") { Enabled = false });
            }

            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Abrir pasta dos contextos", null, (_, _) => OpenFolder(contexts.Folder)));
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The resume menu could not be built.");
        }
    }

    private void ChooseProfile(GeneralSettings settings, string? id)
    {
        try
        {
            settings.SaveProfile(id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "The resume choice could not be saved.");
        }
    }

    private void ChooseContext(GeneralSettings settings, string? id)
    {
        try
        {
            settings.SaveContext(id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogError(exception, "The meeting context choice could not be saved.");
        }
    }

    private void CreateContext(MeetingContexts contexts)
    {
        try
        {
            var path = contexts.CreateNew();
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // No app is associated with .md files: fall back to Notepad.
                System.Diagnostics.Process.Start("notepad.exe", $"\"{path}\"");
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "A new meeting context could not be created.");
        }
    }

    private void ShowGeneralSettings()
    {
        try
        {
            using var form = new GeneralSettingsForm(
                services.GetRequiredService<GeneralSettings>(),
                (int)services.GetRequiredService<SuggestionInterval>().Value.TotalSeconds);
            form.ShowDialog();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The general settings window could not open.");
        }
    }

    private void ShowModelSettings()
    {
        try
        {
            using var form = new ModelsForm(
                services.GetRequiredService<ModelSettings>(),
                services.GetRequiredService<FolderShortcuts>().Models,
                new Uri(services.GetRequiredService<IConfiguration>()["Llm:Endpoint"] ?? "http://127.0.0.1:11434"),
                Session.IsActive);
            form.ShowDialog();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The models window could not open.");
        }
    }

    private void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The folder {Path} could not be opened.", path);
        }
    }

    private Task StartCaptureAsync() => Session.StartAsync(CancellationToken.None);

    private Task StopCaptureAsync() => Session.StopAsync(CancellationToken.None);

    private async Task ExitAsync()
    {
        try
        {
            await Session.StopAsync(CancellationToken.None);
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    private static Icon CreateIcon(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            graphics.FillEllipse(brush, 4, 4, 24, 24);
        }

        return Icon.FromHandle(bitmap.GetHicon());
    }
}
