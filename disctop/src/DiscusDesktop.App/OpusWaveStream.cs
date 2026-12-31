using System.IO;
using Concentus;
using Concentus.Oggfile;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>Decodes a local Ogg Opus file to 48 kHz 16-bit stereo PCM, with duration and seeking (Media Foundation cannot open .opus).</summary>
internal sealed class OpusWaveStream : WaveStream
{
    private const int Rate = 48000, Channels = 2, FrameBytes = Channels * 2;

    private readonly FileStream _file;
    private OpusOggReadStream _opus;
    private byte[] _pending = [];
    private int _pendingPos;
    private long _position; // bytes, always a whole frame
    private long _skipBytes; // after a seek the decoder resumes at a page start; this much is dropped to land on the target

    public OpusWaveStream(string path)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            _opus = new OpusOggReadStream(OpusCodecFactory.CreateDecoder(Rate, Channels), _file);
            Length = (long)Math.Round(_opus.TotalTime.TotalSeconds * Rate) * FrameBytes;
            if (Length <= 0 && !_opus.HasNextPacket)
                throw new InvalidDataException("Not a readable Ogg Opus file.");
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public override WaveFormat WaveFormat { get; } = new(Rate, 16, Channels);

    public override long Length { get; }

    public override long Position
    {
        get => _position;
        set
        {
            var frames = Math.Clamp(value, 0, Length) / FrameBytes;
            var target = TimeSpan.FromSeconds((double)frames / Rate);
            // A reader that hit the end stays at the end after SeekTo, so start a fresh one for every seek.
            _file.Position = 0;
            _opus = new OpusOggReadStream(OpusCodecFactory.CreateDecoder(Rate, Channels), _file);
            if (target > TimeSpan.Zero)
                _opus.SeekTo(target);
            _pending = [];
            _pendingPos = 0;
            var gap = target - _opus.CurrentTime;
            _skipBytes = gap > TimeSpan.Zero ? (long)Math.Round(gap.TotalSeconds * Rate) * FrameBytes : 0;
            _position = frames * FrameBytes;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var written = 0;
        count -= count % FrameBytes;
        if (_position >= Length)
            return 0; // a seek to the end stays at the end
        while (written < count)
        {
            if (_pendingPos >= _pending.Length)
            {
                if (!_opus.HasNextPacket)
                    break;
                var pcm = _opus.DecodeNextPacket();
                if (pcm is null)
                    continue;
                _pending = new byte[pcm.Length * 2];
                Buffer.BlockCopy(pcm, 0, _pending, 0, _pending.Length);
                _pendingPos = 0;
                if (_skipBytes > 0)
                {
                    var drop = (int)Math.Min(_skipBytes, _pending.Length);
                    _pendingPos = drop;
                    _skipBytes -= drop;
                }
                continue;
            }
            var n = Math.Min(count - written, _pending.Length - _pendingPos);
            Buffer.BlockCopy(_pending, _pendingPos, buffer, offset + written, n);
            _pendingPos += n;
            written += n;
        }
        _position += written;
        return written;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _file.Dispose();
        base.Dispose(disposing);
    }
}





