using System.Net;
using System.Security.Cryptography;
using System.Text;
using LifeTracker.Application.Abstractions;
using LifeTracker.Infrastructure.Shared;
using LifeTracker.Journal.Application;
using LifeTracker.Journal.Contracts;
using LifeTracker.Journal.Infrastructure;
using LifeTracker.Operations.Infrastructure;
using LifeTracker.Presentation.Api;
using LifeTracker.State.Application;
using LifeTracker.State.Contracts;
using LifeTracker.State.Infrastructure;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace LifeTracker.Host;

public sealed record ApiHostSettings(string RuntimeRoot, int Port = 17841, int? ExperimentalJournalModelPort = null,
    string? ExperimentalJournalAudioRoot = null, int? ExperimentalJournalEncoderPort = null,
    string? ExperimentalJournalEncoderToken = null);

public sealed class LocalApiHost : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly SqliteStore store;
    private LocalApiHost(WebApplication app, SqliteStore store) => (this.app, this.store) = (app, store);
    public Uri Address => new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
    public Task StartAsync(CancellationToken ct = default) => app.StartAsync(ct);
    public Task WaitForShutdownAsync(CancellationToken ct = default) => app.WaitForShutdownAsync(ct);

    public static async Task<LocalApiHost> CreateAsync(ApiHostSettings settings, IUtcClock? clock = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(settings.RuntimeRoot) || settings.Port is < 0 or > 65535)
        {
            throw new ArgumentException("Invalid local API configuration.");
        }

        Directory.CreateDirectory(settings.RuntimeRoot);
        var existing = File.Exists(Path.Combine(settings.RuntimeRoot, "lifetracker.sqlite"));
        var token = await ProfileCredential.LoadOrCreateAsync(settings.RuntimeRoot, !existing, ct);
        var store = existing ? await SqliteStore.OpenExistingAsync(settings.RuntimeRoot, ct) : await SqliteStore.CreateAsync(settings.RuntimeRoot, ct);
        try
        {
            var profileId = await SqliteProfileInitializer.InitializeAsync(store, ct);
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
            builder.Logging.ClearProviders();
            builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(10));
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Listen(IPAddress.Loopback, settings.Port);
                options.Limits.MaxRequestBodySize = 65536;
            });
            clock ??= new SystemUtcClock();
            var repository = new SqliteStateRepository(store);
            var journal = new SqliteJournalRepository(store);
            if (settings.ExperimentalJournalModelPort is { } modelPort)
            {
                if (settings.ExperimentalJournalEncoderPort is { } encoderPort)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(settings.ExperimentalJournalEncoderToken);
                    builder.Services.AddSingleton<IJournalMemoryEncoder>(_ =>
                        new LocalJournalMemoryEncoder(encoderPort, settings.ExperimentalJournalEncoderToken));
                }
                var replyClock = clock;
                builder.Services.AddSingleton<IJournalReplyGenerator>(_ => new LlamaJournalReplyGenerator(modelPort));
                builder.Services.AddSingleton<IGenerateJournalReply>(services =>
                    new GenerateJournalReplyHandler(journal,
                        new SqliteJournalRepository(store, services.GetService<IJournalMemoryEncoder>()),
                        services.GetRequiredService<IJournalReplyGenerator>(), replyClock));
            }
            if (settings.ExperimentalJournalAudioRoot is { } audioRoot)
            {
                if (!Path.IsPathFullyQualified(audioRoot)) { throw new ArgumentException("Expected an absolute audio runtime path."); }
                var transcriber = new WhisperJournalAudioTranscriber(Path.Combine(audioRoot, "build/bin/whisper-cli"),
                    Path.Combine(audioRoot, "build/bin/whisper-vad-speech-segments"),
                    Path.Combine(audioRoot, "ggml-small.bin"), Path.Combine(audioRoot, "vad.bin"));
                var files = new JournalAudioFiles(settings.RuntimeRoot);
                var queue = new SqliteJobQueue(store, clock, new RandomRetryJitter());
                builder.Services.AddSingleton(services => new JournalAudioService(
                    profileId, new(files, queue), new(files, queue, transcriber), queue, files,
                    services.GetRequiredService<ILogger<JournalAudioService>>()));
                builder.Services.AddSingleton<IJournalAudioJobs>(services => services.GetRequiredService<JournalAudioService>());
                builder.Services.AddHostedService(services => services.GetRequiredService<JournalAudioService>());
            }
            await journal.PrepareMessageFeedAsync(profileId, ct);
            builder.Services.AddSingleton<IListJournalMessages>(new JournalMessageFeedQuery(journal,
                new HmacJournalFeedCursorCodec(SHA256.HashData(Encoding.UTF8.GetBytes("journal-feed-v1:" + token))), clock));
            builder.Services.AddSingleton<IAcceptJournalText>(new AcceptJournalTextHandler(journal, clock));
            builder.Services.AddSingleton<IGetJournalMessage>(new GetJournalMessageQuery(journal));
            builder.Services.AddSingleton<ICorrectJournalText>(new CorrectJournalMessageHandler(journal, clock));
            builder.Services.AddSingleton<IGetJournalTextHistory>(new JournalTextHistoryQuery(journal));
            builder.Services.AddSingleton<IPutBehaviorEvidence>(new PutBehaviorEvidenceHandler(journal, clock));
            builder.Services.AddSingleton<IReadBehaviorPatterns>(new ReadBehaviorPatternsQuery(journal, clock));
            builder.Services.AddSingleton<IUtcClock>(clock);
            builder.Services.AddSingleton<IRecordAssessments>(new RecordAssessmentsHandler(repository, clock));
            builder.Services.AddSingleton<IReviseAssessment>(new ReviseAssessmentHandler(repository, clock));
            builder.Services.AddSingleton<IGetCurrentState>(new CurrentStateQuery(repository, clock));
            builder.Services.AddSingleton<IGetAssessmentHistory>(new AssessmentHistoryQuery(repository,
                new HmacHistoryCursorCodec(SHA256.HashData(Encoding.UTF8.GetBytes(token))), clock));
            var app = builder.Build();
            ApiPipeline.Configure(app, profileId, token);
            return new(app, store);
        }
        catch { await store.DisposeAsync(); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        try { await app.StopAsync(); await app.DisposeAsync(); }
        finally { await store.DisposeAsync(); }
    }
}
