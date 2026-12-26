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

    /// <summary>Stops, and lets the computer's output go.</summary>
    void Stop();
}

/// <summary>Where the cleaned songs are heard too (<see cref="ComparePlayer"/>): the headphones chosen in GZJam, or the usual output.</summary>
internal sealed class SoundPlayer(string settingsFile) : ISoundPlayer
{
    private int _stream;
    private int? _device;

    public bool Playing => _stream != 0 && Sound.ChannelIsActive(_stream) is PlaybackState.Playing or PlaybackState.Stalled;

    public TimeSpan Position => _stream == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Max(0, Sound.ChannelBytes2Seconds(_stream, Sound.ChannelGetPosition(_stream))));

    public string? Play(string path, TimeSpan from)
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
            _stream = Sound.CreateStream(path, 0, 0, BassFlags.Default);
            if (_stream != 0 && Sound.ChannelSetPosition(_stream, Sound.ChannelSeconds2Bytes(_stream, from.TotalSeconds)) && Sound.ChannelPlay(_stream))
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
