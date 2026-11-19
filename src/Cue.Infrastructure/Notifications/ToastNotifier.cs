using Cue.Application.Ports;
using Microsoft.Extensions.Logging;
using Microsoft.Toolkit.Uwp.Notifications;

namespace Cue.Infrastructure.Notifications;

/// <summary>Shows Windows toasts. A failure to show one is logged and never propagates.</summary>
public sealed class ToastNotifier : INotifier
{
    private readonly ILogger<ToastNotifier> logger;

    public ToastNotifier(ILogger<ToastNotifier> logger) => this.logger = logger;

    public void Notify(string title, string message) => Show(title, message);

    public void NotifyQuestions(IReadOnlyList<string> questions) =>
        Show("Cue: perguntas sugeridas", string.Join(Environment.NewLine, questions.Select(q => $"• {q}")));

    private void Show(string title, string body)
    {
        try
        {
            new ToastContentBuilder()
                .AddText(title)
                .AddText(body)
                .Show();
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Failed to show the toast '{Title}'.", title);
        }
    }
}
