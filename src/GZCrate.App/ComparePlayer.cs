using System.Runtime.InteropServices;
using GZJam.Audio;
using ManagedBass;
using Sound = ManagedBass.Bass;

namespace GZCrate.App;

/// <summary>Plays a song and its cleaned copy to compare them; tests have one that makes no sound.</summary>
internal interface IComparePlayer : IDisposable
{
    bool Playing { get; }

    /// <summary>Where the song is, as heard; also while stopped, where Play goes on.</summary>
    TimeSpan Position { get; set; }

    /// <summary>The song to play from its start, stopped; null for none.</summary>
    void Load(Recording? sound);

    /// <summary>Plays this instead, at the same moment of the same song.</summary>
    void Switch(Recording sound);

    /// <summary>Plays on from where it is, or says why it can't, for the DJ.</summary>
    string? Play();

    void Stop();

    /// <summary>Stops and lets the computer's output go: GZJam opened, and the sound is its own now.</summary>
    void Release();
}

/// <summary>
/// How GZCrate plays a song it cleans (#275) or trims: on the output its player uses
/// (<see cref="PlayOutput"/>), opened when Play is pressed, never sooner.
/// </summary>
internal sealed class ComparePlayer(Func<(AudioDevice? Device, string? Why)> output) : IComparePlayer
{
    private CompareMix? _mix;
    private Recording? _sound;
    private StreamProcedure? _fill;   // kept: BASS calls it
    private float[] _buffer = [];
    private int _stream, _from;
    private int? _device;

    public bool Playing => _stream != 0 && Sound.ChannelIsActive(_stream) is PlaybackState.Playing or PlaybackState.Stalled;

    public TimeSpan Position
    {
        get => _sound is null ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Min(_sound.Samples, _from + Played) / (double)_sound.Rate);
        set
        {
            bool playing = Playing;
            Stop();
            _from = _sound is null ? 0 : (int)Math.Clamp(value.TotalSeconds * _sound.Rate, 0, _sound.Samples);
            if (playing)
                Play();
        }
    }

    private int Played => _stream == 0 ? 0 : (int)(Math.Max(0, Sound.ChannelGetPosition(_stream)) / (2 * sizeof(float)));

    public void Load(Recording? sound)
    {
        Stop();
        _sound = sound;
        _from = 0;
    }

    public void Switch(Recording sound)
    {
        _sound = sound;
        if (_mix is { } mix)
            mix.Wanted = sound;
    }

    public string? Play()
    {
        if (_sound is not { } sound || Playing)
            return null;
        try
        {
            var engine = SongReader.Engine;
            var (device, why) = output();
            if (device is null)
                return why;
            if (_device is { } old && old != device.Index)
                Release();
            Stop();
            if (_from >= sound.Samples - sound.Rate / 10)
                _from = 0;   // it was at the end: from the start again
            engine.EnsureInitialized(device.Index);
            _device = device.Index;
            Sound.CurrentDevice = device.Index;
            _mix = new CompareMix(sound.Rate) { At = _from, Wanted = sound };
            _fill = Fill;
            _stream = Sound.CreateStream(sound.Rate, 2, BassFlags.Float, _fill);
            if (_stream == 0)
                return $"The sound didn't start (BASS error: {Sound.LastError}).";
            Sound.ChannelSetAttribute(_stream, ChannelAttribute.Buffer, 0.15f);   // short, so a switch is heard at once
            if (Sound.ChannelPlay(_stream))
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
                SongReader.Engine.UseNoSoundDevice();   // reading and saving songs never touch the output
        }
    }

    // On BASS's own thread.
    private int Fill(int handle, IntPtr buffer, int length, IntPtr user)
    {
        int floats = length / sizeof(float);
        if (_buffer.Length < floats)
            _buffer = new float[floats];
        int got = (_mix?.Fill(_buffer.AsSpan(0, floats)) ?? 0) * 2;
        Marshal.Copy(_buffer, 0, buffer, got);
        return got * sizeof(float) | (got < floats ? (int)StreamProcedureType.End : 0);
    }

    public void Stop()
    {
        if (_stream == 0)
            return;
        _from = (int)(Position.TotalSeconds * _sound!.Rate);
        Sound.StreamFree(_stream);   // waits for Fill to be done
        _stream = 0;
        _mix = null;
    }

    public void Release()
    {
        Stop();
        if (_device is not { } device)
            return;
        _device = null;
        SongReader.Engine.ReleaseDevice(device);
        SongReader.Engine.UseNoSoundDevice();
    }

    public void Dispose() => Release();
}
