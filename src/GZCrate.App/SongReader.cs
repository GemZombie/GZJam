using GZJam.Audio;
using ManagedBass;
using Sound = ManagedBass.Bass;

namespace GZCrate.App;

/// <summary>A song that can't be read, or is no song to clean or trim; the message says why.</summary>
internal sealed class SongReadException(string message) : Exception(message);

/// <summary>Reads a song file's sound whole, in every format GZJam plays, to clean it (#275) or trim it (#526).</summary>
internal static class SongReader
{
    private static readonly Lazy<AudioEngine> s_engine = new(() => new AudioEngine());

    /// <summary>
    /// GZJam's sound engine, started when first needed and kept while GZCrate is open: it plays
    /// through an output only while the DJ listens to a cleaned song or a recording.
    /// </summary>
    public static AudioEngine Engine
    {
        get
        {
            try
            {
                return s_engine.Value;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or TypeInitializationException)
            {
                throw new SongReadException("GZCrate's sound libraries aren't here");
            }
        }
    }

    /// <summary>The song's sound, at the file's own rate. Throws <see cref="SongReadException"/>, saying why it can't.</summary>
    /// <param name="longest">The longest song to read; <see cref="SongCleaner.Longest"/> if not said.</param>
    public static Recording Read(string path, CancellationToken stop = default, TimeSpan? longest = null)
    {
        Engine.UseNoSoundDevice();
        int stream;
        try
        {
            stream = SongFile.Open(path);
        }
        catch (AudioException e)
        {
            throw new SongReadException(e.Message.TrimEnd('.'));
        }
        try
        {
            var info = Sound.ChannelGetInfo(stream);
            if (info.Channels > 2)
                throw new SongReadException("it has more than two channels");
            long bytes = Sound.ChannelGetLength(stream);
            if (bytes <= 0)
                throw new SongReadException("its length can't be told");
            var most = longest ?? SongCleaner.Longest;
            if (Sound.ChannelBytes2Seconds(stream, bytes) > most.TotalSeconds)
                throw new SongReadException($"it's longer than {most.TotalMinutes:0} minutes");

            int channels = info.Channels, samples = (int)(bytes / sizeof(float) / channels), read = 0;
            var sound = new float[channels][];
            for (int c = 0; c < channels; c++)
                sound[c] = new float[samples];
            var buffer = new float[32_768 * channels];
            while (read < samples)
            {
                stop.ThrowIfCancellationRequested();
                int got = Sound.ChannelGetData(stream, buffer, buffer.Length * sizeof(float)) / sizeof(float) / channels;
                if (got <= 0)
                    break;
                got = Math.Min(got, samples - read);
                for (int i = 0; i < got; i++)
                    for (int c = 0; c < channels; c++)
                        sound[c][read + i] = buffer[i * channels + c];
                read += got;
            }
            if (read == 0)
                throw new SongReadException("there's no sound in it");
            // A damaged end: what's there, so the copy isn't padded with silence.
            if (read < samples)
                for (int c = 0; c < channels; c++)
                    Array.Resize(ref sound[c], read);
            return new Recording(sound, info.Frequency);
        }
        finally
        {
            Sound.StreamFree(stream);
        }
    }
}
