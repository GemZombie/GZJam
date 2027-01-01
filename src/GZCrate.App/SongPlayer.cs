using GZJam.Audio;
using GZJam.Library;
using ManagedBass;
using ManagedBass.Mix;
using Sound = ManagedBass.Bass;

namespace GZCrate.App;

/// <summary>Plays the songs in GZCrate's lists, one at a time (#593); tests have one that makes no sound.</summary>
internal interface ISongPlayer : IDisposable
{
    /// <summary>A song is loaded, playing or not.</summary>
    bool IsLoaded { get; }

    bool Playing { get; }

    /// <summary>The song played to its end.</summary>
    bool Ended { get; }

    /// <summary>It plays from the file itself, too big to hold in memory: the file is in use until it's unloaded.</summary>
    bool HoldsFile { get; }

    /// <summary>Where the song is, as heard.</summary>
    TimeSpan Position { get; set; }

    TimeSpan Length { get; }

    /// <summary>0 to 1, as on the slider.</summary>
    double Volume { get; set; }

    /// <summary>
    /// Loads a song in place of the one before, stopped at its start; or says why it can't, for the DJ.
    /// Of two asked for one after the other, the later stays.
    /// </summary>
    /// <param name="gainDb">Turned up or down by this, so songs are about as loud as each other.</param>
    Task<string?> LoadAsync(string path, double gainDb);

    /// <summary>Reads a song now that may be played next, so it starts at once.</summary>
    void ReadAhead(string path);

    /// <summary>The song's picture, for one GZJam hasn't analyzed; null if it can't be made.</summary>
    Task<Waveform?> DrawAsync(string path, CancellationToken stop);

    /// <summary>Plays on from where it is, or says why it can't, for the DJ.</summary>
    string? Play();

    void Pause();

    /// <summary>Stops and lets the computer's output go, with the song kept where it was: GZJam opened, or another window plays.</summary>
    void Release();

    /// <summary>Lets the song go too.</summary>
    void Unload();
}

/// <summary>
/// The player under the songs. A song is read whole into memory, as GZJam's decks play it, so its
/// file can be tagged, renamed, moved or deleted while it's heard. The output is opened when Play is
/// pressed, never sooner.
/// </summary>
/// <param name="output">Where to play, or why not: <see cref="PlayOutput.Find"/>.</param>
internal sealed class SongPlayer(Func<(AudioDevice? Device, string? Why)> output) : ISongPlayer
{
    private SongCache? _songs;
    private SongMemory? _memory;
    private int _stream, _mixer;   // the song, decoded; and what plays it on the output
    private int? _device;
    private bool _wanted;   // it's to be playing: not paused
    private int _asked;
    private double _volume = 1, _gainDb;

    private SongCache Songs => _songs ??= new SongCache();

    public bool IsLoaded => _stream != 0;

    public bool Playing => _wanted && _mixer != 0 && Sound.ChannelIsActive(_mixer) is PlaybackState.Playing or PlaybackState.Stalled;

    public bool Ended => _wanted && _mixer != 0 && Sound.ChannelIsActive(_mixer) == PlaybackState.Stopped && Length - Read < TimeSpan.FromSeconds(1);

    public bool HoldsFile => _stream != 0 && _memory is null;

    public TimeSpan Length => _stream == 0 ? TimeSpan.Zero : TimeOf(Sound.ChannelGetLength(_stream));

    /// <summary>Where it's been read to, ahead of what's heard.</summary>
    private TimeSpan Read => _stream == 0 ? TimeSpan.Zero : TimeOf(Sound.ChannelGetPosition(_stream));

    public TimeSpan Position
    {
        get
        {
            if (_mixer == 0)
                return Read;
            long heard = BassMix.ChannelGetPosition(_stream, PositionFlags.Bytes);
            return heard < 0 ? Read : TimeOf(heard);
        }
        set
        {
            if (_stream == 0)
                return;
            long bytes = Sound.ChannelSeconds2Bytes(_stream, Math.Clamp(value.TotalSeconds, 0, Length.TotalSeconds));
            if (_mixer == 0)
                Sound.ChannelSetPosition(_stream, bytes);
            else
                BassMix.ChannelSetPosition(_stream, bytes, PositionFlags.Bytes | PositionFlags.MixerReset);   // heard at once, without what was on its way
        }
    }

    private TimeSpan TimeOf(long bytes) => TimeSpan.FromSeconds(Math.Max(0, Sound.ChannelBytes2Seconds(_stream, Math.Max(0, bytes))));

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            if (_mixer != 0)
                Sound.ChannelSetAttribute(_mixer, ChannelAttribute.Volume, _volume * _volume);   // as loudness is heard
        }
    }

    public async Task<string?> LoadAsync(string path, double gainDb)
    {
        int asked = ++_asked;
        Unload(keepAsked: true);
        try
        {
            var songs = Songs;
            var (stream, memory) = await Task.Run(() =>
            {
                SongReader.Engine.UseNoSoundDevice();
                var read = songs.Take(path);
                try
                {
                    return (GZJam.Audio.SongFile.Open(path, read), read);
                }
                catch
                {
                    read?.Release();
                    throw;
                }
            });
            if (asked != _asked)
            {
                Sound.StreamFree(stream);
                memory?.Release();
                return null;
            }
            (_stream, _memory, _gainDb) = (stream, memory, gainDb);
            return null;
        }
        catch (Exception e) when (e is AudioException or SongReadException or BassException)
        {
            return asked != _asked ? null : e.Message.TrimEnd('.');
        }
    }

    public void ReadAhead(string path) => Songs.ReadAhead([path]);

    public async Task<Waveform?> DrawAsync(string path, CancellationToken stop)
    {
        try
        {
            var songs = Songs;
            return await Task.Run(() => new TrackAnalyzer(SongReader.Engine) { Songs = songs }.Analyze(path, detectBpm: false, cancellationToken: stop).Waveform, stop);
        }
        catch (Exception e) when (e is OperationCanceledException or AudioException or SongReadException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? Play()
    {
        if (_stream == 0 || Playing)
            return null;
        if (Ended || Length - Position < TimeSpan.FromMilliseconds(100))
        {
            CloseMixer();
            Position = TimeSpan.Zero;   // it was at the end: from the start again
        }
        else if (_mixer != 0 && Sound.ChannelIsActive(_mixer) == PlaybackState.Stopped)
            CloseMixer();   // it had ended, and was put somewhere else since: a stream that's over isn't played on
        try
        {
            if (_mixer == 0 && Open() is { } why)
                return why;
            _wanted = true;
            if (Sound.ChannelPlay(_mixer))
                return null;
            string error = $"The sound didn't start (BASS error: {Sound.LastError}).";
            Release();
            return error;
        }
        catch (Exception e) when (e is AudioException or SongReadException or BassException)
        {
            Release();
            return $"The sound didn't start: {e.Message.TrimEnd('.')}.";
        }
        finally
        {
            SongReader.Engine.UseNoSoundDevice();   // reading and saving songs never touch the output
        }
    }

    /// <summary>Opens the output, with the song on it; or says why it can't.</summary>
    private string? Open()
    {
        var (device, why) = output();
        if (device is null)
            return why;
        SongReader.Engine.EnsureInitialized(device.Index, waitIfBusy: false);
        _device = device.Index;
        Sound.CurrentDevice = device.Index;
        _mixer = BassMix.CreateMixerStream(Sound.ChannelGetInfo(_stream).Frequency, 2, BassFlags.Float | BassFlags.MixerEnd);
        if (_mixer == 0 || !BassMix.MixerAddChannel(_mixer, _stream, BassFlags.MixerChanDownMix))
        {
            string error = $"The sound didn't start (BASS error: {Sound.LastError}).";
            Release();
            return error;
        }
        Sound.ChannelSetAttribute(_stream, ChannelAttribute.Volume, Math.Pow(10, _gainDb / 20));
        Volume = _volume;
        return null;
    }

    public void Pause()
    {
        _wanted = false;
        if (_mixer != 0)
            Sound.ChannelPause(_mixer);
    }

    private void CloseMixer()
    {
        if (_mixer == 0)
            return;
        var heard = Position;
        BassMix.MixerRemoveChannel(_stream);
        Sound.StreamFree(_mixer);
        _mixer = 0;
        Position = heard;   // not what had been read ahead of it
    }

    public void Release()
    {
        _wanted = false;
        CloseMixer();
        if (_device is not { } device)
            return;
        _device = null;
        SongReader.Engine.ReleaseDevice(device);
        SongReader.Engine.UseNoSoundDevice();
    }

    public void Unload() => Unload(keepAsked: false);

    private void Unload(bool keepAsked)
    {
        if (!keepAsked)
            _asked++;   // one being loaded isn't wanted any more
        _wanted = false;
        CloseMixer();   // the output stays open: the next song is on its way
        if (_stream != 0)
            Sound.StreamFree(_stream);
        _stream = 0;
        _memory?.Release();
        _memory = null;
    }

    public void Dispose()
    {
        Unload();
        Release();
        _songs?.Dispose();
        _songs = null;
    }
}
