using DoopGames.Assets;
using DoopGames.Audio;

namespace DoopGames.Tests;

[Collection("Engine")]
public class AudioTests
{
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "TestAssets", name);

    [Theory]
    [InlineData("tone-stereo.ogg", 44100, 2, 1.5)]
    [InlineData("tone-mono.ogg", 22050, 1, 0.5)]
    [InlineData("tone-24bit.wav", 22050, 1, 0.5)]
    [InlineData("tone-float.wav", 22050, 2, 0.5)]
    public void Decoders_read_ogg_and_wav(string file, int rate, int channels, double seconds)
    {
        using var d = AudioDecoder.Open(Asset(file));
        Assert.Equal(rate, d.SampleRate);
        Assert.Equal(channels, d.Channels);
        Assert.InRange(d.Duration.TotalSeconds, seconds - 0.02, seconds + 0.02);

        // A sine wave: loud, and never beyond -1..1.
        var buffer = new float[4096 * channels];
        int read = d.Read(buffer, 0, buffer.Length);
        Assert.Equal(buffer.Length, read);
        float peak = buffer.Max(MathF.Abs);
        Assert.InRange(peak, 0.05f, 1.001f); // the test tones are quiet (ffmpeg makes them at 1/8 volume)

        // Rewinding starts again from the same samples (what looping relies on).
        var first = buffer.Take(64).ToArray();
        d.Rewind();
        var again = new float[64];
        d.Read(again, 0, 64);
        Assert.Equal(first, again);
    }

    [Fact]
    public void Ogg_and_unusual_wav_files_become_sound_effects()
    {
        using var assets = new AssetManager(null, Path.Combine(AppContext.BaseDirectory, "TestAssets"));
        var ogg = assets.GetSound("tone-stereo.ogg");
        Assert.True(ogg != null, string.Join("\n", Log.Entries.TakeLast(3).Select(e => e.Message))); // MonoGame alone fails with "Specified stream is not a wave file"
        Assert.InRange(ogg!.Duration.TotalSeconds, 1.45, 1.55);
        var wav24 = assets.GetSound("tone-24bit.wav");
        Assert.NotNull(wav24); // 24-bit: decoded by the engine when MonoGame can't
        Assert.InRange(wav24!.Duration.TotalSeconds, 0.45, 0.55);
    }

    [Fact]
    public void Music_plays_loops_crossfades_and_stops()
    {
        using var assets = new AssetManager(null, Path.Combine(AppContext.BaseDirectory, "TestAssets"));
        Music.Assets = assets;
        try
        {
            Music.Play("tone-mono.ogg");
            Assert.True(Music.IsPlaying);
            Assert.Equal("tone-mono.ogg", Music.Current);
            Assert.InRange(Music.Length, 0.45, 0.55);

            // Looping: after more than the track's length, it's still playing.
            for (int i = 0; i < 50; i++) { Music.Update(1 / 60f); Thread.Sleep(16); }
            Assert.True(Music.IsPlaying);

            // Playing the same track again doesn't restart it.
            Music.Play("tone-mono.ogg");
            Assert.Equal("tone-mono.ogg", Music.Current);

            // Crossfade: the new track becomes current at once; the old one fades out.
            Music.Play("tone-stereo.ogg", fadeSeconds: 0.2f);
            Assert.Equal("tone-stereo.ogg", Music.Current);
            for (int i = 0; i < 30; i++) Music.Update(1 / 60f);
            Assert.True(Music.IsPlaying);

            Music.Stop(fadeSeconds: 0.1f);
            Assert.Null(Music.Current);
            Assert.False(Music.IsPlaying);
            for (int i = 0; i < 20; i++) Music.Update(1 / 60f);

            // A missing file warns instead of crashing.
            int warnings = Log.Entries.Count(e => e.Level == LogLevel.Warning);
            Music.Play("nope.ogg");
            Assert.Null(Music.Current);
            Assert.Equal(warnings + 1, Log.Entries.Count(e => e.Level == LogLevel.Warning));
        }
        finally
        {
            Music.StopAll();
            Music.Assets = null;
        }
    }

    [Fact]
    public void A_track_that_doesnt_loop_finishes()
    {
        using var assets = new AssetManager(null, Path.Combine(AppContext.BaseDirectory, "TestAssets"));
        Music.Assets = assets;
        try
        {
            Music.Play("tone-mono.ogg", loop: false); // 0.5 s
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (Music.IsPlaying && watch.Elapsed < TimeSpan.FromSeconds(3))
            {
                Music.Update(1 / 60f);
                Thread.Sleep(16);
            }
            Assert.False(Music.IsPlaying);
            Assert.InRange(watch.Elapsed.TotalSeconds, 0.3, 2.5);
        }
        finally
        {
            Music.StopAll();
            Music.Assets = null;
        }
    }
}
