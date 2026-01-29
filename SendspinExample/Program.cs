// Sendspin SDK Example - Minimal Player
// A complete example showing how to build a synchronized audio player using the Sendspin SDK.
// This example uses NAudio with WASAPI for audio output on Windows.
//
// For more information, see:
// - SDK Wiki: https://github.com/chrisuthe/windowsSpin/wiki
// - NuGet Package: https://www.nuget.org/packages/Sendspin.SDK/

using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Sendspin.SDK.Audio;
using Sendspin.SDK.Client;
using Sendspin.SDK.Connection;
using Sendspin.SDK.Discovery;
using Sendspin.SDK.Models;
using Sendspin.SDK.Synchronization;

// ============================================================================
// LOGGING SETUP
// ============================================================================
using var loggerFactory = LoggerFactory.Create(builder =>
{
    builder.AddConsole();
    builder.SetMinimumLevel(LogLevel.Information);
});

var logger = loggerFactory.CreateLogger<Program>();
logger.LogInformation("Sendspin SDK Example - Minimal Player");
logger.LogInformation("======================================");

// ============================================================================
// CORE SDK COMPONENTS
// ============================================================================

// Clock synchronizer - uses Kalman filter for microsecond-accurate time sync
var clockSync = new KalmanClockSynchronizer(
    loggerFactory.CreateLogger<KalmanClockSynchronizer>());

// Decoder factory - handles Opus, FLAC, and PCM
var decoderFactory = new AudioDecoderFactory();

// ============================================================================
// AUDIO PIPELINE FACTORIES
// ============================================================================

// Buffer factory - creates a timed buffer for each audio stream
Func<AudioFormat, IClockSynchronizer, ITimedAudioBuffer> bufferFactory =
    (format, sync) =>
    {
        var buffer = new TimedAudioBuffer(
            format,
            sync,
            bufferCapacityMs: 8000,  // 8 seconds max buffer
            syncOptions: SyncCorrectionOptions.Default,
            logger: loggerFactory.CreateLogger<TimedAudioBuffer>());

        buffer.TargetBufferMilliseconds = 250;  // Start playing after 250ms buffered
        return buffer;
    };

// Player factory - creates our WASAPI player
Func<IAudioPlayer> playerFactory =
    () => new SimpleWasapiPlayer(loggerFactory.CreateLogger<SimpleWasapiPlayer>());

// Source factory - bridges timed buffer to player
Func<ITimedAudioBuffer, Func<long>, IAudioSampleSource> sourceFactory =
    (buffer, getCurrentTime) => new BufferedAudioSampleSource(buffer, getCurrentTime);

// ============================================================================
// CREATE AUDIO PIPELINE
// ============================================================================

var pipeline = new AudioPipeline(
    loggerFactory.CreateLogger<AudioPipeline>(),
    decoderFactory,
    clockSync,
    bufferFactory,
    playerFactory,
    sourceFactory,
    precisionTimer: null,           // Use default high-precision timer
    waitForConvergence: true,       // Wait for clock sync before playing
    convergenceTimeoutMs: 5000);    // Max 5 seconds wait

pipeline.StateChanged += (sender, state) =>
    logger.LogInformation("Pipeline state: {State}", state);

pipeline.ErrorOccurred += (sender, error) =>
    logger.LogError("Pipeline error: {Message}", error.Message);

// ============================================================================
// DISCOVER SERVERS
// ============================================================================

var discovery = new MdnsServerDiscovery(
    loggerFactory.CreateLogger<MdnsServerDiscovery>());

discovery.ServerFound += (sender, server) =>
    logger.LogInformation("Found server: {Name} at {Uri}", server.Name, server.GetWebSocketUri());

discovery.ServerLost += (sender, server) =>
    logger.LogInformation("Lost server: {Name}", server.Name);

await discovery.StartAsync();
logger.LogInformation("Scanning for Sendspin servers (5 seconds)...");
await Task.Delay(5000);

var servers = discovery.Servers.ToList();
if (servers.Count == 0)
{
    logger.LogError("No Sendspin servers found!");
    logger.LogError("Make sure Music Assistant is running with Sendspin enabled.");
    logger.LogError("You can also connect directly by modifying the code with a server URL.");
    return;
}

logger.LogInformation("Found {Count} server(s)", servers.Count);

// ============================================================================
// CREATE CLIENT
// ============================================================================

var connection = new SendspinConnection(
    loggerFactory.CreateLogger<SendspinConnection>());

var capabilities = new ClientCapabilities
{
    ClientName = "SDK Example Player",
    ProductName = "Sendspin SDK Example",
    Manufacturer = "Example",
    SoftwareVersion = "1.0.0"
};

// Create client WITH the audio pipeline - this enables automatic audio handling
var client = new SendspinClientService(
    loggerFactory.CreateLogger<SendspinClientService>(),
    connection,
    clockSync,
    capabilities,
    audioPipeline: pipeline);

// Subscribe to events
client.ConnectionStateChanged += (sender, state) =>
    logger.LogInformation("Connection state: {State}", state);

client.GroupStateChanged += (sender, group) =>
{
    var meta = group.Metadata;
    if (meta != null)
    {
        logger.LogInformation("Now playing: {Title} by {Artist}",
            meta.Title ?? "Unknown",
            meta.Artist ?? "Unknown");
    }
    logger.LogInformation("Playback: {State}, Volume: {Volume}%",
        group.PlaybackState, group.Volume);
};

client.ClockSyncConverged += (sender, status) =>
    logger.LogInformation("Clock sync converged! Offset: {Offset:F2}ms, Drift: {Drift:F1}us/s",
        status.OffsetMicroseconds / 1000.0,
        status.DriftMicrosecondsPerSecond);

// ============================================================================
// CONNECT TO SERVER
// ============================================================================

var serverUri = servers.First().GetWebSocketUri();
logger.LogInformation("Connecting to {Uri}...", serverUri);

try
{
    await client.ConnectAsync(serverUri);
    logger.LogInformation("Connected to {ServerName}!", client.ServerName);
    logger.LogInformation("");
    logger.LogInformation("Audio should now be playing!");
    logger.LogInformation("Press Enter to disconnect and exit...");
}
catch (Exception ex)
{
    logger.LogError(ex, "Failed to connect to server");
    return;
}

// ============================================================================
// KEEP RUNNING
// ============================================================================

Console.ReadLine();

logger.LogInformation("Disconnecting...");
await client.DisconnectAsync();
await discovery.StopAsync();
logger.LogInformation("Goodbye!");

// ============================================================================
// AUDIO PLAYER IMPLEMENTATION
// ============================================================================

/// <summary>
/// Simple WASAPI audio player using NAudio.
/// This is the main interface you need to implement for your platform.
/// </summary>
public sealed class SimpleWasapiPlayer : IAudioPlayer
{
    private readonly ILogger _logger;
    private WasapiOut? _wasapiOut;
    private WaveFormat? _waveFormat;
    private SampleSourceProvider? _provider;

    public AudioPlayerState State { get; private set; } = AudioPlayerState.Uninitialized;
    public float Volume { get; set; } = 1.0f;
    public bool IsMuted { get; set; }
    public int OutputLatencyMs { get; private set; }

    public event EventHandler<AudioPlayerState>? StateChanged;
    public event EventHandler<AudioPlayerError>? ErrorOccurred;

    public SimpleWasapiPlayer(ILogger logger)
    {
        _logger = logger;
    }

    public Task InitializeAsync(AudioFormat format, CancellationToken ct = default)
    {
        _logger.LogDebug("Initializing audio player: {SampleRate}Hz, {Channels}ch",
            format.SampleRate, format.Channels);

        // Create NAudio wave format (SDK always outputs 32-bit float)
        _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate, format.Channels);

        // Create WASAPI output in shared mode with 50ms latency
        _wasapiOut = new WasapiOut(
            AudioClientShareMode.Shared,
            latency: 50);

        OutputLatencyMs = 50;

        SetState(AudioPlayerState.Stopped);
        _logger.LogInformation("Audio player initialized (latency: {Latency}ms)", OutputLatencyMs);

        return Task.CompletedTask;
    }

    public void SetSampleSource(IAudioSampleSource source)
    {
        _provider = new SampleSourceProvider(source, _waveFormat!);
        _wasapiOut?.Init(_provider);
        _logger.LogDebug("Sample source set");
    }

    public void Play()
    {
        _wasapiOut?.Play();
        SetState(AudioPlayerState.Playing);
        _logger.LogDebug("Playback started");
    }

    public void Pause()
    {
        _wasapiOut?.Pause();
        SetState(AudioPlayerState.Paused);
        _logger.LogDebug("Playback paused");
    }

    public void Stop()
    {
        _wasapiOut?.Stop();
        SetState(AudioPlayerState.Stopped);
        _logger.LogDebug("Playback stopped");
    }

    public Task SwitchDeviceAsync(string? deviceId, CancellationToken ct = default)
    {
        // For this minimal example, device switching is not implemented
        _logger.LogWarning("Device switching not implemented in this example");
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _wasapiOut?.Stop();
        _wasapiOut?.Dispose();
        _wasapiOut = null;
        _logger.LogDebug("Audio player disposed");
        return ValueTask.CompletedTask;
    }

    private void SetState(AudioPlayerState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }
}

/// <summary>
/// Bridges IAudioSampleSource to NAudio's ISampleProvider.
/// </summary>
internal sealed class SampleSourceProvider : ISampleProvider
{
    private readonly IAudioSampleSource _source;

    public WaveFormat WaveFormat { get; }

    public SampleSourceProvider(IAudioSampleSource source, WaveFormat format)
    {
        _source = source;
        WaveFormat = format;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        return _source.Read(buffer, offset, count);
    }
}

/// <summary>
/// Bridges ITimedAudioBuffer to IAudioSampleSource.
/// Provides current local time to the buffer for synchronized sample release.
/// </summary>
internal sealed class BufferedAudioSampleSource : IAudioSampleSource
{
    private readonly ITimedAudioBuffer _buffer;
    private readonly Func<long> _getCurrentTimeMicroseconds;

    public AudioFormat Format => _buffer.Format;

    public BufferedAudioSampleSource(
        ITimedAudioBuffer buffer,
        Func<long> getCurrentTimeMicroseconds)
    {
        _buffer = buffer;
        _getCurrentTimeMicroseconds = getCurrentTimeMicroseconds;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var currentTime = _getCurrentTimeMicroseconds();
        var span = buffer.AsSpan(offset, count);
        var read = _buffer.Read(span, currentTime);

        // Fill remainder with silence if underrun
        if (read < count)
        {
            buffer.AsSpan(offset + read, count - read).Fill(0f);
        }

        // Always return requested count to keep NAudio happy
        return count;
    }
}
