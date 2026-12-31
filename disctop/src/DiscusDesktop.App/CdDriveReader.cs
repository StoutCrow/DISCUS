using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using DiscusDesktop.Core;
using Microsoft.Win32.SafeHandles;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>Optional tags written to a ripped CD track WAV file.</summary>
public sealed record CdTrackMetadata(
    string? Title = null,
    string? Artist = null,
    string? Album = null,
    string? AlbumArtist = null,
    uint Year = 0);

/// <summary>Windows optical drive enumeration, CD TOC reading, and raw Red Book CDDA ripping.</summary>
public static class CdDriveReader
{
    private const uint GenericRead = 0x80000000;
    private const uint FileShareReadWrite = 0x00000001 | 0x00000002;
    private const uint OpenExisting = 3;

    private const uint IoctlCdromReadToc = 0x00024000;
    private const uint IoctlCdromRawRead = 0x0002403E;

    private const int TrackModeCdda = 2;
    private const int CookedSectorBytes = 2048;
    private const int SectorsPerRead = 26;
    private const byte LeadOutTrackNumber = 0xAA;

    [StructLayout(LayoutKind.Sequential)]
    private struct RawReadInfo
    {
        public long DiskOffset;
        public uint SectorCount;
        public int TrackMode;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        [Out] byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref RawReadInfo lpInBuffer,
        uint nInBufferSize,
        [Out] byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    /// <summary>Enumerates optical (CD/DVD) drives on this machine.</summary>
    public static IReadOnlyList<DriveInfo> GetOpticalDrives() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.CDRom).ToList();

    /// <summary>Reads the CD Table of Contents from the specified drive letter.</summary>
    public static CdToc ReadToc(char driveLetter)
    {
        using var handle = OpenDrive(driveLetter);
        var tocBuffer = new byte[804];

        if (!DeviceIoControl(handle, IoctlCdromReadToc, IntPtr.Zero, 0, tocBuffer, (uint)tocBuffer.Length, out _, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to read CD TOC from drive {char.ToUpperInvariant(driveLetter)}:");

        int firstTrack = tocBuffer[2];
        int lastTrack = tocBuffer[3];
        if (firstTrack is < 1 or > 99 || lastTrack < firstTrack || lastTrack > 99)
            throw new InvalidDataException($"Invalid CD TOC track range: {firstTrack}..{lastTrack}.");

        var rawEntries = new List<(int TrackNumber, int StartLba)>();
        var leadOutLba = 0;
        var foundLeadOut = false;

        var entryCount = Math.Min(lastTrack - firstTrack + 2, 100);
        for (var i = 0; i < entryCount; i++)
        {
            var offset = 4 + i * 8;
            var trackNum = tocBuffer[offset + 2];
            var lba = MsfToLba(tocBuffer[offset + 5], tocBuffer[offset + 6], tocBuffer[offset + 7]);

            if (trackNum == LeadOutTrackNumber)
            {
                leadOutLba = lba;
                foundLeadOut = true;
                break;
            }

            rawEntries.Add((trackNum, lba));
        }

        if (!foundLeadOut)
            throw new InvalidDataException("CD TOC did not contain a lead-out track entry.");

        var tracks = new List<CdTrackEntry>(rawEntries.Count);
        for (var i = 0; i < rawEntries.Count; i++)
        {
            var (number, startLba) = rawEntries[i];
            var nextLba = i + 1 < rawEntries.Count ? rawEntries[i + 1].StartLba : leadOutLba;
            var lengthSectors = Math.Max(0, nextLba - startLba);
            tracks.Add(new CdTrackEntry(number, startLba, lengthSectors, DiscReader.DurationFromSectors(lengthSectors)));
        }

        return new CdToc(firstTrack, lastTrack, leadOutLba, tracks);
    }

    /// <summary>Rips a CD audio track to a 44.1 kHz 16-bit stereo WAV file and writes TagLib metadata.</summary>
    public static Task ExtractTrackToWavAsync(
        char driveLetter,
        CdTrackEntry track,
        string outputWavPath,
        CdTrackMetadata? metadata = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputWavPath);

        return Task.Run(() =>
        {
            WriteTrackWav(driveLetter, track, outputWavPath, progress, ct);
            ApplyTags(outputWavPath, track.Number, metadata);
        }, ct);
    }

    /// <summary>Extracts a CD audio track to a temporary WAV file for immediate playback.</summary>
    public static void ExtractPreviewWav(
        char driveLetter,
        CdTrackEntry track,
        string tempPath,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempPath);

        WriteTrackWav(driveLetter, track, tempPath, progress: null, ct);
    }

    private static void WriteTrackWav(
        char driveLetter,
        CdTrackEntry track,
        string outputPath,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var handle = OpenDrive(driveLetter);
        var buffer = new byte[SectorsPerRead * DiscReader.RawSectorBytes];
        var totalSectors = track.LengthSectors;
        var sectorsRead = 0;

        using var writer = new WaveFileWriter(outputPath, new WaveFormat(44100, 16, 2));
        while (sectorsRead < totalSectors)
        {
            ct.ThrowIfCancellationRequested();

            var count = Math.Min(SectorsPerRead, totalSectors - sectorsRead);
            var info = new RawReadInfo
            {
                DiskOffset = (long)(track.StartLba + sectorsRead) * CookedSectorBytes,
                SectorCount = (uint)count,
                TrackMode = TrackModeCdda
            };

            var expectedBytes = count * DiscReader.RawSectorBytes;
            if (!DeviceIoControl(
                    handle,
                    IoctlCdromRawRead,
                    ref info,
                    (uint)Marshal.SizeOf<RawReadInfo>(),
                    buffer,
                    (uint)expectedBytes,
                    out var bytesReturned,
                    IntPtr.Zero))
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    $"Failed to read raw CD audio at LBA {track.StartLba + sectorsRead} from drive {char.ToUpperInvariant(driveLetter)}:");
            }

            writer.Write(buffer, 0, (int)Math.Min(bytesReturned, expectedBytes));
            sectorsRead += count;
            progress?.Report(totalSectors > 0 ? (double)sectorsRead / totalSectors : 1.0);
        }
    }

    private static void ApplyTags(string wavPath, int trackNumber, CdTrackMetadata? metadata)
    {
        using var tagFile = TagLib.File.Create(wavPath);
        tagFile.Tag.Track = (uint)Math.Max(0, trackNumber);

        if (metadata is not null)
        {
            if (!string.IsNullOrWhiteSpace(metadata.Title))
                tagFile.Tag.Title = metadata.Title;
            if (!string.IsNullOrWhiteSpace(metadata.Artist))
                tagFile.Tag.Performers = [metadata.Artist];
            if (!string.IsNullOrWhiteSpace(metadata.Album))
                tagFile.Tag.Album = metadata.Album;
            if (!string.IsNullOrWhiteSpace(metadata.AlbumArtist))
                tagFile.Tag.AlbumArtists = [metadata.AlbumArtist];
            if (metadata.Year > 0)
                tagFile.Tag.Year = metadata.Year;
        }

        tagFile.Save();
    }

    private static SafeFileHandle OpenDrive(char driveLetter)
    {
        var path = $@"\\.\{char.ToUpperInvariant(driveLetter)}:";
        var handle = CreateFile(path, GenericRead, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"Failed to open optical drive {char.ToUpperInvariant(driveLetter)}:");
        return handle;
    }

    private static int MsfToLba(int minutes, int seconds, int frames) =>
        ((minutes * 60 + seconds) * DiscReader.SectorsPerSecond + frames) - DiscReader.PregapSectors;
}
