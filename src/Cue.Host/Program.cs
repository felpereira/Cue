using Cue.Application;
using Cue.Application.Ports;
using Cue.Domain;
using Cue.Host;
using Cue.Infrastructure;
using Cue.Infrastructure.Audio;
using Cue.Infrastructure.Contexts;
using Cue.Infrastructure.Files;
using Cue.Infrastructure.Llm;
using Cue.Infrastructure.Logging;
using Cue.Infrastructure.Models;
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
var modelSettings = new ModelSettings(ReadPath("Models:SettingsPath"));
services.AddSingleton(modelSettings);
services.AddSingleton(new FolderShortcuts(ReadPath("Output:Directory"), ReadPath("Prompts:Directory"), ReadPath("Models:Directory")));

// A profile saved on the models screen wins over appsettings.json.
string WhisperModelPath() =>
    ModelCatalog.FindWhisper(modelSettings.Whisper) is { } profile
        ? Path.Combine(ReadPath("Models:Directory"), profile.FileName)
        : ReadPath("Whisper:ModelPath");

string LlmModelName() =>
    ModelCatalog.FindLlm(modelSettings.Llm)?.OllamaModel ?? builder.Configuration["Llm:Model"] ?? "llama3.1:8b";

// What this run loads. The models screen can save something else, which only applies after a restart.
var startupWhisperFile = Path.GetFileName(WhisperModelPath());
var startupLlmModel = LlmModelName();

// Question mode trades some accuracy for speed: a small model, the physical cores and an audio window of the right size.
string QuestionWhisperModelPath() =>
    Environment.ExpandEnvironmentVariables(builder.Configuration["QuestionMode:WhisperModelPath"]
        ?? Path.Combine(ReadPath("Models:Directory"), ModelCatalog.DefaultWhisper.FileName));

services.AddSingleton<QuestionMode>();
services.AddSingleton<ITranscriber>(provider =>
{
    var logger = provider.GetRequiredService<ILogger<WhisperTranscriber>>();
    string? Vocabulary()
    {
        var general = provider.GetRequiredService<GeneralSettings>();
        return provider.GetRequiredService<MeetingContexts>().ReadVocabulary(general.ContextId, general.ProfileId);
    }

    return new SwitchingTranscriber(
        new WhisperTranscriber(WhisperModelPath(), logger, Vocabulary),
        new WhisperTranscriber(QuestionWhisperModelPath(), logger, Vocabulary,
            new WhisperTuning(Math.Max(1, Environment.ProcessorCount / 2), FitAudioContext: true)),
        provider.GetRequiredService<QuestionMode>());
});
services.AddSingleton<ILlmClient>(provider =>
{
    try
    {
        return new OllamaClient(new Uri(builder.Configuration["Llm:Endpoint"] ?? string.Empty), LlmModelName());
    }
    catch (Exception exception) when (exception is ArgumentException or UriFormatException)
    {
        provider.GetRequiredService<ILogger<OllamaClient>>()
            .LogError(exception, "LLM endpoint rejected; suggestions and summaries run without the LLM.");
        return new UnavailableLlmClient("The configured LLM endpoint is not a valid loopback address.");
    }
});
services.AddSingleton<ILlmHealthCheck>(provider => (ILlmHealthCheck)provider.GetRequiredService<ILlmClient>());
services.AddSingleton<IStreamingLlmClient>(provider => (IStreamingLlmClient)provider.GetRequiredService<ILlmClient>());
services.AddSingleton(provider =>
    new MarkdownPromptProvider(ReadPath("Prompts:Directory"), provider.GetRequiredService<ILogger<MarkdownPromptProvider>>()));
services.AddSingleton(_ => new MeetingContexts(ReadPath("Contexts:Directory")));
services.AddSingleton<ContextualProfileSource>();
services.AddSingleton<IProfileSource>(provider => provider.GetRequiredService<ContextualProfileSource>());
// Every prompt the LLM receives carries the meeting context chosen in the tray menu.
services.AddSingleton<IPromptProvider>(provider => new ContextualPromptProvider(
    provider.GetRequiredService<MarkdownPromptProvider>(),
    provider.GetRequiredService<MeetingContexts>(),
    provider.GetRequiredService<GeneralSettings>()));
services.AddSingleton<ISummaryFileWriter>(_ => new MarkdownFileWriter(ReadPath("Output:Directory")));
services.AddSingleton<TrayHost>();
services.AddSingleton<ICaptureIndicator>(provider => provider.GetRequiredService<TrayHost>());
services.AddHostedService(provider => provider.GetRequiredService<TrayHost>());
services.AddSingleton<SummaryService>();
services.AddSingleton<ISummaryGenerator>(provider => provider.GetRequiredService<SummaryService>());
services.AddSingleton<SuggestionCycle>();
services.AddSingleton(new GeneralSettings(ReadPath("General:SettingsPath")));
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
services.AddSingleton(_ => new MicrophoneSettings(ReadPath("Audio:MicrophoneSettingsPath")));
services.AddSingleton<IReadOnlyList<IAudioCaptureSource>>(provider =>
    [CaptureSources.CreateMicrophone(provider.GetRequiredService<MicrophoneSettings>()), CaptureSources.CreateLoopback()]);
services.AddSingleton<IReadOnlyList<IReadinessCheck>>(provider =>
[
    new AudioDeviceCheck(provider.GetRequiredService<MicrophoneSettings>()),
    new WhisperLanguageCheck(WhisperModelPath()),
    new PromptLanguageCheck(provider.GetRequiredService<MarkdownPromptProvider>()),
]);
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
services.AddSingleton(provider => new ActiveOptions(
    startupWhisperFile,
    startupLlmModel,
    () => (Path.GetFileName(WhisperModelPath()), LlmModelName()),
    provider.GetRequiredService<GeneralSettings>(),
    (int)provider.GetRequiredService<SuggestionInterval>().Value.TotalSeconds,
    provider.GetRequiredService<LiveWindowOptions>().Display,
    () => provider.GetRequiredService<MeetingContexts>().List()
        .FirstOrDefault(c => c.Id == provider.GetRequiredService<GeneralSettings>().ContextId)?.Title));
services.AddSingleton<SegmentImprover>();
services.AddSingleton<SessionFeed>();
services.AddSingleton<QuestionResponder>();
services.AddSingleton<MeetingSession>();
services.AddSingleton<IImprovementFlush>(provider => provider.GetRequiredService<MeetingSession>());
services.AddHostedService<SuggestionWorker>();

await builder.Build().RunAsync();
