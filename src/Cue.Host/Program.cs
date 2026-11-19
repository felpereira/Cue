using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Cue.Host;
using Cue.Infrastructure;
using Cue.Infrastructure.Audio;
using Cue.Infrastructure.Files;
using Cue.Infrastructure.Llm;
using Cue.Infrastructure.Logging;
using Cue.Infrastructure.Notifications;
using Cue.Infrastructure.Persistence;
using Cue.Infrastructure.Prompts;
using Cue.Infrastructure.Transcription;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

string ReadPath(string key) =>
    Environment.ExpandEnvironmentVariables(builder.Configuration[key] ?? throw new InvalidOperationException($"Missing setting {key}."));

builder.Services.Configure<HostOptions>(options =>
{
    options.ShutdownTimeout = TimeSpan.FromMinutes(10);
    options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});

builder.Logging.ClearProviders();
builder.Logging.AddProvider(new FileLoggerProvider(ReadPath("Storage:LogDirectory")));

var services = builder.Services;
services.AddSingleton<IClock, SystemClock>();
services.AddSingleton<INotifier, ToastNotifier>();
services.AddSingleton<IMeetingRepository>(_ =>
{
    var databasePath = ReadPath("Storage:DatabasePath");
    Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
    return new SqliteMeetingRepository($"Data Source={databasePath}");
});
services.AddSingleton<ITranscriber>(provider =>
    new WhisperTranscriber(ReadPath("Whisper:ModelPath"), provider.GetRequiredService<ILogger<WhisperTranscriber>>()));
services.AddSingleton<ILlmClient>(provider =>
{
    try
    {
        return new OllamaClient(new Uri(builder.Configuration["Llm:Endpoint"] ?? string.Empty), builder.Configuration["Llm:Model"] ?? "llama3.1:8b");
    }
    catch (Exception exception) when (exception is ArgumentException or UriFormatException)
    {
        provider.GetRequiredService<ILogger<OllamaClient>>()
            .LogError(exception, "LLM endpoint rejected; suggestions and summaries run without the LLM.");
        return new UnavailableLlmClient("The configured LLM endpoint is not a valid loopback address.");
    }
});
services.AddSingleton<ILlmHealthCheck>(provider => (ILlmHealthCheck)provider.GetRequiredService<ILlmClient>());
services.AddSingleton<IPromptProvider>(provider =>
    new MarkdownPromptProvider(ReadPath("Prompts:Directory"), provider.GetRequiredService<ILogger<MarkdownPromptProvider>>()));
services.AddSingleton<ISummaryFileWriter>(_ => new MarkdownFileWriter(ReadPath("Output:Directory")));
services.AddSingleton<TrayHost>();
services.AddSingleton<ICaptureIndicator>(provider => provider.GetRequiredService<TrayHost>());
services.AddHostedService(provider => provider.GetRequiredService<TrayHost>());
services.AddSingleton<SummaryService>();
services.AddSingleton<ISummaryGenerator>(provider => provider.GetRequiredService<SummaryService>());
services.AddSingleton<SuggestionCycle>();
services.AddSingleton(provider =>
{
    var interval = SuggestionInterval.FromSeconds(int.TryParse(builder.Configuration["Suggestions:IntervalSeconds"], out var seconds) ? seconds : 0);
    if (interval.WasCorrected)
    {
        provider.GetRequiredService<ILogger<SuggestionWorker>>()
            .LogWarning("Suggestions:IntervalSeconds is outside 30-600; using 420 seconds (7 minutes).");
    }

    return interval;
});
services.AddSingleton<IReadOnlyList<IAudioCaptureSource>>(
    _ => [CaptureSources.CreateMicrophone(), CaptureSources.CreateLoopback()]);
services.AddSingleton(provider =>
{
    var mode = TranscriptDisplay.Parse(builder.Configuration["LiveWindow:Display"], out var isInvalid);
    if (isInvalid)
    {
        provider.GetRequiredService<ILogger<LiveTranscriptForm>>()
            .LogWarning("LiveWindow:Display must be Both or ImprovedOnly; using Both.");
    }

    return new LiveWindowOptions(mode);
});
services.AddSingleton<SegmentImprover>();
services.AddSingleton<SessionFeed>();
services.AddSingleton<MeetingSession>();
services.AddSingleton<IImprovementFlush>(provider => provider.GetRequiredService<MeetingSession>());
services.AddHostedService<SuggestionWorker>();

await builder.Build().RunAsync();
