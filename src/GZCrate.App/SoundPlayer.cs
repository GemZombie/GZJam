using GZJam.Audio;
using ManagedBass;
using Sound = ManagedBass.Bass;

namespace GZCrate.App;

/// <summary>Plays a recording to check its splits; tests have one that makes no sound.</summary>
internal interface ISoundPlayer : IDisposable
{
    bool Playing { get; }

    /// <summary>What's heard now, from the file's start.</summary>
    TimeSpan Position { get; }

    /// <summary>Plays a file from a moment on, or says why it can't, for the DJ.</summary>
    string? Play(string path, TimeSpan from);

    /// <summary>Plays a few seconds of 16-bit stereo, which are at <paramref name="at"/> in the file, and stops at their end.</summary>
    string? Play(short[] sound, int rate, TimeSpan at);

    /// <summary>Stops, and lets the computer's output go.</summary>
    void Stop();
}

/// <summary>Where the cleaned songs are heard too (<see cref="ComparePlayer"/>): the headphones chosen in GZJam, or the usual output.</summary>
internal sealed class SoundPlayer(string settingsFile) : ISoundPlayer
{
    private int _stream;
    private int? _device;
    private TimeSpan _from;   // where in the file a part being played starts

    public bool Playing => _stream != 0 && Sound.ChannelIsActive(_stream) is PlaybackState.Playing or PlaybackState.Stalled;

    public TimeSpan Position => _stream == 0 ? TimeSpan.Zero : _from + TimeSpan.FromSeconds(Math.Max(0, Sound.ChannelBytes2Seconds(_stream, Sound.ChannelGetPosition(_stream))));

    public string? Play(string path, TimeSpan from) => Start(() =>
    {
        _stream = Sound.CreateStream(path, 0, 0, BassFlags.Default);
        return _stream != 0 && Sound.ChannelSetPosition(_stream, Sound.ChannelSeconds2Bytes(_stream, from.TotalSeconds));
    }, TimeSpan.Zero);

    public string? Play(short[] sound, int rate, TimeSpan at) => Start(() => (_stream = Open(sound, rate)) != 0, at);

    /// <summary>A stream of just this sound, on the device in use, that ends with it; 0 if BASS can't.</summary>
    internal static int Open(short[] sound, int rate)
    {
        int stream = Sound.CreateStream(rate, 2, BassFlags.Default, StreamProcedureType.Push);
        if (stream != 0)
            _ = Sound.StreamPutData(stream, sound, sound.Length * sizeof(short) | (int)StreamProcedureType.End);
        return stream;
    }

    private string? Start(Func<bool> open, TimeSpan from)
    {
        Stop();
        try
        {
            var (device, why) = ComparePlayer.Output(settingsFile);
            if (device is null)
                return why;
            SongReader.Engine.EnsureInitialized(device.Index);
            _device = device.Index;
            Sound.CurrentDevice = device.Index;
            _from = from;
            if (open() && Sound.ChannelPlay(_stream))
                return null;
            string error = $"The sound didn't start (BASS error: {Sound.LastError}).";
            Stop();
            return error;
        }
        catch (Exception e) when (e is AudioException or SongReadException or BassException)
        {
            return $"The sound didn't start: {e.Message.TrimEnd('.')}.";
        }
        finally
        {
            if (_device is not null)
                SongReader.Engine.UseNoSoundDevice();
        }
    }

    public void Stop()
    {
        if (_stream != 0)
            Sound.StreamFree(_stream);
        _stream = 0;
        if (_device is not { } device)
            return;
        _device = null;
        SongReader.Engine.ReleaseDevice(device);
        SongReader.Engine.UseNoSoundDevice();
    }

    public void Dispose() => Stop();
}
