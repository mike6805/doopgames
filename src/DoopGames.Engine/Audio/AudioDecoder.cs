using System.Text;
using Microsoft.Xna.Framework.Audio;
using NVorbis;

namespace DoopGames.Audio;

/// <summary>
/// Reads audio files as interleaved float samples (-1..1), a piece at a time, so long files never have to be in
/// memory at once. Supports Ogg Vorbis (.ogg, via NVorbis, which MonoGame already ships) and WAV (PCM 8/16/24/32-bit
/// and 32-bit float).
/// </summary>
public abstract class AudioDecoder : IDisposable
{
    public int SampleRate { get; protected init; }
    public int Channels { get; protected init; }
    /// <summary>Length in frames (one sample per channel), or -1 if unknown.</summary>
    public long TotalFrames { get; protected init; } = -1;
    public TimeSpan Duration => TotalFrames < 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(TotalFrames / (double)SampleRate);

    /// <summary>Reads up to <paramref name="count"/> samples (a multiple of Channels). Returns 0 at the end.</summary>
    public abstract int Read(float[] buffer, int offset, int count);

    /// <summary>Goes back to the start (for looping).</summary>
    public abstract void Rewind();

    public abstract void Dispose();

    /// <summary>Opens a file, choosing the decoder from its contents ("OggS" or "RIFF"/"WAVE").</summary>
    public static AudioDecoder Open(string path)
    {
        var stream = File.OpenRead(path);
        try
        {
            Span<byte> magic = stackalloc byte[4];
            int n = stream.Read(magic);
            stream.Position = 0;
            if (n == 4 && magic.SequenceEqual("OggS"u8)) return new VorbisDecoder(stream);
            if (n == 4 && magic.SequenceEqual("RIFF"u8)) return new WavDecoder(stream);
            throw new InvalidDataException($"{Path.GetFileName(path)} isn't an Ogg Vorbis or WAV file.");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Decodes a whole file into 16-bit PCM bytes, the form MonoGame's SoundEffect takes.</summary>
    public static (byte[] Pcm, int SampleRate, int Channels) DecodeAll(string path)
    {
        using var decoder = Open(path);
        if (decoder.Channels is < 1 or > 2) throw new InvalidDataException($"{Path.GetFileName(path)} has {decoder.Channels} channels; sounds can be mono or stereo.");
        var pcm = new MemoryStream(decoder.TotalFrames > 0 ? (int)Math.Min(int.MaxValue, decoder.TotalFrames * decoder.Channels * 2) : 1 << 16);
        var floats = new float[4096 * decoder.Channels];
        var bytes = new byte[floats.Length * 2];
        int read;
        while ((read = decoder.Read(floats, 0, floats.Length)) > 0)
        {
            int count = ToPcm16(floats, read, bytes, 1f);
            pcm.Write(bytes, 0, count);
        }
        return (pcm.ToArray(), decoder.SampleRate, decoder.Channels);
    }

    /// <summary>Loads a sound effect from any supported file (MonoGame's own loader only reads WAV).</summary>
    public static SoundEffect LoadSoundEffect(string path)
    {
        var (pcm, rate, channels) = DecodeAll(path);
        return new SoundEffect(pcm, rate, channels == 1 ? AudioChannels.Mono : AudioChannels.Stereo);
    }

    /// <summary>Converts float samples to little-endian 16-bit PCM, applying <paramref name="gain"/>. Returns the byte count.</summary>
    public static int ToPcm16(float[] samples, int count, byte[] output, float gain)
    {
        for (int i = 0; i < count; i++)
        {
            int v = (int)MathF.Round(Math.Clamp(samples[i] * gain, -1f, 1f) * 32767f);
            output[i * 2] = (byte)v;
            output[i * 2 + 1] = (byte)(v >> 8);
        }
        return count * 2;
    }
}

internal sealed class VorbisDecoder : AudioDecoder
{
    private readonly VorbisReader _reader;

    public VorbisDecoder(Stream stream)
    {
        _reader = new VorbisReader(stream, closeOnDispose: true);
        SampleRate = _reader.SampleRate;
        Channels = _reader.Channels;
        TotalFrames = _reader.TotalSamples;
    }

    public override int Read(float[] buffer, int offset, int count)
    {
        count -= count % Channels;
        return count <= 0 ? 0 : _reader.ReadSamples(buffer, offset, count);
    }

    public override void Rewind() => _reader.SamplePosition = 0;

    public override void Dispose() => _reader.Dispose();
}

internal sealed class WavDecoder : AudioDecoder
{
    private readonly Stream _stream;
    private readonly long _dataStart, _dataLength;
    private readonly int _bitsPerSample;
    private readonly bool _float;
    private long _position; // bytes into the data chunk
    private byte[] _raw = Array.Empty<byte>();

    public WavDecoder(Stream stream)
    {
        _stream = stream;
        using var r = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "RIFF") throw new InvalidDataException("Not a RIFF file.");
        r.ReadUInt32();
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WAVE") throw new InvalidDataException("Not a WAVE file.");
        int format = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            var id = Encoding.ASCII.GetString(r.ReadBytes(4));
            long size = r.ReadUInt32();
            long next = stream.Position + size + (size & 1); // chunks are padded to even sizes
            if (id == "fmt ")
            {
                format = r.ReadUInt16();
                Channels = r.ReadUInt16();
                SampleRate = (int)r.ReadUInt32();
                r.ReadUInt32(); // byte rate
                r.ReadUInt16(); // block align
                _bitsPerSample = r.ReadUInt16();
                if (format == 0xFFFE && size >= 40) // WAVE_FORMAT_EXTENSIBLE: the real format is in the sub-format GUID
                {
                    r.ReadUInt16(); r.ReadUInt16(); r.ReadUInt32();
                    format = r.ReadUInt16();
                }
            }
            else if (id == "data")
            {
                _dataStart = stream.Position;
                _dataLength = Math.Min(size, stream.Length - _dataStart);
                break;
            }
            stream.Position = next;
        }
        if (_dataStart == 0 || Channels == 0) throw new InvalidDataException("The WAV file has no audio data.");
        _float = format == 3;
        if (!(format == 1 && _bitsPerSample is 8 or 16 or 24 or 32) && !(_float && _bitsPerSample == 32))
            throw new InvalidDataException($"Unsupported WAV format ({format}, {_bitsPerSample}-bit). Use PCM or 32-bit float.");
        int bytesPerFrame = _bitsPerSample / 8 * Channels;
        TotalFrames = _dataLength / bytesPerFrame;
        _stream.Position = _dataStart;
    }

    public override int Read(float[] buffer, int offset, int count)
    {
        int bytesPerSample = _bitsPerSample / 8;
        count -= count % Channels;
        long left = (_dataLength - _position) / bytesPerSample;
        int samples = (int)Math.Min(count, left - left % Channels);
        if (samples <= 0) return 0;
        int bytes = samples * bytesPerSample;
        if (_raw.Length < bytes) _raw = new byte[bytes];
        int got = 0;
        while (got < bytes)
        {
            int n = _stream.Read(_raw, got, bytes - got);
            if (n <= 0) break;
            got += n;
        }
        samples = got / bytesPerSample;
        _position += samples * bytesPerSample;
        for (int i = 0; i < samples; i++)
        {
            int p = i * bytesPerSample;
            buffer[offset + i] = _bitsPerSample switch
            {
                8 => (_raw[p] - 128) / 128f,
                16 => (short)(_raw[p] | _raw[p + 1] << 8) / 32768f,
                24 => ((_raw[p] << 8 | _raw[p + 1] << 16 | _raw[p + 2] << 24) >> 8) / 8388608f,
                _ => _float ? BitConverter.ToSingle(_raw, p) : BitConverter.ToInt32(_raw, p) / 2147483648f,
            };
        }
        return samples;
    }

    public override void Rewind()
    {
        _position = 0;
        _stream.Position = _dataStart;
    }

    public override void Dispose() => _stream.Dispose();
}
