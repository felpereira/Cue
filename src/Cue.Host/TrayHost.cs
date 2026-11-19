using System.Drawing;
using System.Windows.Forms;
using Cue.Application;
using Cue.Application.Ports;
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
        var exitItem = new ToolStripMenuItem("Sair", null, (_, _) => Fire(ExitAsync));
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([startItem, stopItem, liveItem, exitItem]);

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
                services.GetRequiredService<LiveWindowOptions>().Display);
            liveForm.Show();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The live transcript window could not open.");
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
