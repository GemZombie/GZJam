using GZJam.Audio;

namespace GZCrate.App.Tests;

/// <summary>A player that makes no sound, and says what it was asked.</summary>
internal sealed class QuietSongs : ISongPlayer
{
    public string? Path { get; private set; }
    public int Loads { get; private set; }
    public int Started { get; private set; }
    public int Released { get; private set; }
    public bool IsDisposed { get; private set; }
    public bool IsLoading { get; private set; }
    public string? Broken { get; set; }
    public Waveform? Picture { get; set; }
    public TaskCompletionSource? Loading { get; set; }

    public bool IsLoaded => Path is not null;
    public bool Playing { get; private set; }
    public bool Ended { get; private set; }
    public bool HoldsFile => false;
    public TimeSpan Position { get; set; }
    public TimeSpan Length => IsLoaded ? TimeSpan.FromMinutes(3) : TimeSpan.Zero;
    public double Volume { get; set; }

    public async Task<string?> LoadAsync(string path, double gainDb)
    {
        Unload();
        IsLoading = true;
        if (Loading is { } loading)
            await loading.Task;
        IsLoading = false;
        Loads++;
        if (Broken is null)
            Path = path;
        return Broken;
    }

    public void ReadAhead(string path) { }
    public Task<Waveform?> DrawAsync(string path, CancellationToken stop) => Task.FromResult(Picture);

    public string? Play()
    {
        if (Ended)
            Position = TimeSpan.Zero;
        (Playing, Ended) = (true, false);
        Started++;
        return null;
    }

    public void Pause() => (Playing, Ended) = (false, false);
    public void End() => (Playing, Ended, Position) = (false, true, Length);
    public void Unplug() => Playing = false;

    public void Release()
    {
        Pause();
        Released++;
    }

    public void Unload()
    {
        Pause();
        (Path, Position) = (null, TimeSpan.Zero);
    }

    public void Dispose()
    {
        Unload();
        IsDisposed = true;
    }
}
