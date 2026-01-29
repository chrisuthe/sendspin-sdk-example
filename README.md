# Sendspin SDK Example

A minimal example application demonstrating how to build a synchronized multi-room audio player using the [Sendspin SDK](https://www.nuget.org/packages/Sendspin.SDK/).

## What This Example Does

This console application:

1. **Discovers servers** - Scans the network for Sendspin-compatible servers (like Music Assistant) via mDNS
2. **Connects** - Establishes a WebSocket connection and performs clock synchronization
3. **Plays audio** - Receives audio streams and plays them in sync with other Sendspin players
4. **Shows metadata** - Logs track information (title, artist) as it changes

## Prerequisites

- **.NET 10 SDK** (or .NET 8 with minor modifications)
- **Windows** (this example uses NAudio with WASAPI)
- A **Sendspin-compatible server** running on your network (e.g., [Music Assistant](https://music-assistant.io/) with the Sendspin provider enabled)

## Running the Example

```bash
cd SendspinExample
dotnet run
```

### Expected Output

```
info: Program[0]
      Sendspin SDK Example - Minimal Player
info: Program[0]
      ======================================
info: Program[0]
      Scanning for Sendspin servers (5 seconds)...
info: MdnsServerDiscovery[0]
      Found server: Music Assistant at ws://192.168.1.100:8927/sendspin
info: Program[0]
      Found 1 server(s)
info: Program[0]
      Connecting to ws://192.168.1.100:8927/sendspin...
info: Program[0]
      Connection state: Connected
info: Program[0]
      Clock sync converged! Offset: 1234567890.12ms, Drift: 0.5us/s
info: Program[0]
      Connected to Music Assistant!
info: Program[0]
      Audio should now be playing!
info: Program[0]
      Now playing: Bohemian Rhapsody by Queen
info: Program[0]
      Playback: Playing, Volume: 75%
```

## Project Structure

```
SendspinExample/
├── Program.cs              # Main application with all code in one file
└── SendspinExample.csproj  # Project file with NuGet references
```

### Key Components in Program.cs

1. **SimpleWasapiPlayer** - Implements `IAudioPlayer` using NAudio's WASAPI output
2. **SampleSourceProvider** - Bridges the SDK's `IAudioSampleSource` to NAudio's `ISampleProvider`
3. **BufferedAudioSampleSource** - Bridges `ITimedAudioBuffer` to `IAudioSampleSource`

## How It Works

```
┌────────────────────────────────────────────────────────────┐
│                     This Example                           │
│  ┌──────────────────────────────────────────────────────┐ │
│  │  SimpleWasapiPlayer (implements IAudioPlayer)         │ │
│  │  └── NAudio WasapiOut for audio output               │ │
│  └──────────────────────────────────────────────────────┘ │
├────────────────────────────────────────────────────────────┤
│                     Sendspin SDK                           │
│  SendspinClientService    AudioPipeline    TimedAudioBuffer│
│  (protocol handling)      (orchestration)  (sync tracking) │
├────────────────────────────────────────────────────────────┤
│  SendspinConnection   KalmanClockSync   OpusDecoder        │
│  (WebSocket)          (timing)          (audio decoding)   │
└────────────────────────────────────────────────────────────┘
```

## Learn More

- **[SDK Wiki](https://github.com/chrisuthe/windowsSpin/wiki)** - Full documentation
- **[Getting Started](https://github.com/chrisuthe/windowsSpin/wiki/Getting-Started)** - Step-by-step guide
- **[Building a Minimal Player](https://github.com/chrisuthe/windowsSpin/wiki/Building-a-Minimal-Player)** - Detailed tutorial
- **[API Reference](https://github.com/chrisuthe/windowsSpin/wiki/API-Reference)** - Interface documentation
- **[NuGet Package](https://www.nuget.org/packages/Sendspin.SDK/)** - SDK package page

## Extending This Example

### Add Sync Correction

For better sync accuracy, use `SyncCorrectionCalculator` with `ReadRaw()`:

```csharp
var correctionProvider = new SyncCorrectionCalculator(
    SyncCorrectionOptions.Default,
    sampleRate: 48000,
    channels: 2);

// In your audio callback:
var read = buffer.ReadRaw(samples, offset, count, currentTime);
correctionProvider.UpdateFromSyncError(
    buffer.SyncErrorMicroseconds,
    buffer.SmoothedSyncErrorMicroseconds);
```

### Support Other Platforms

Replace `SimpleWasapiPlayer` with your platform's audio backend:
- **Linux**: PulseAudio, PipeWire, or ALSA
- **macOS**: AVAudioEngine or AudioToolbox
- **Cross-platform**: SDL2

## License

MIT License - see the main [windowsSpin repository](https://github.com/chrisuthe/windowsSpin) for details.
