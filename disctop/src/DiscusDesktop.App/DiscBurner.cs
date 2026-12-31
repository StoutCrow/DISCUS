using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using DiscusDesktop.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DiscusDesktop.App;

public sealed record BurnDrive(
    string UniqueId,
    string DriveLetter,
    string Name,
    bool HasMedia,
    bool IsBlankOrWritable,
    int FreeAudioSeconds,
    long FreeDataBytes,
    string MediaDescription);

/// <summary>Windows IMAPI2 optical disc burner and Red Book PCM decoder.</summary>
public static class DiscBurner
{
    private const int ImapiAudioSectorsPerSecond = 75;
    private const int ImapiDataSectorBytes = 2048;
    private const int MinRedBookTrackSectors = 300; // 4 seconds minimum per Red Book
    private const int FsiFileSystemIso9660 = 1;
    private const int FsiFileSystemJoliet = 2;

    /// <summary>Enumerates optical drives and current media status via IMAPI2. Returns an empty list if IMAPI2 or optical hardware is unavailable.</summary>
    public static IReadOnlyList<BurnDrive> ListDrives()
    {
        var drives = new List<BurnDrive>();
        object? discMasterObj = null;

        try
        {
            var masterType = Type.GetTypeFromProgID("IMAPI2.MsftDiscMaster2");
            var recorderType = Type.GetTypeFromProgID("IMAPI2.MsftDiscRecorder2");
            if (masterType is null || recorderType is null)
                return drives;

            discMasterObj = Activator.CreateInstance(masterType);
            if (discMasterObj is null)
                return drives;

            dynamic discMaster = discMasterObj;
            int count = discMaster.Count;

            for (var i = 0; i < count; i++)
            {
                string? uniqueId = null;
                try
                {
                    uniqueId = (string)discMaster.Item[i];
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(uniqueId))
                    continue;

                var drive = InspectDrive(recorderType, uniqueId);
                if (drive is not null)
                    drives.Add(drive);
            }
        }
        catch
        {
            // Systems without IMAPI2 or optical drives simply return whatever was collected (or empty).
        }
        finally
        {
            ReleaseCom(discMasterObj);
        }

        return drives;
    }

    private static BurnDrive? InspectDrive(Type recorderType, string uniqueId)
    {
        object? recorderObj = null;
        object? dataWriterObj = null;
        object? audioWriterObj = null;

        try
        {
            recorderObj = Activator.CreateInstance(recorderType);
            if (recorderObj is null)
                return null;

            dynamic recorder = recorderObj;
            recorder.InitializeDiscRecorder(uniqueId);

            var driveLetter = "";
            try
            {
                if (recorder.VolumePathNames is object[] paths && paths.Length > 0 && paths[0] is string firstPath)
                    driveLetter = firstPath.TrimEnd('\\');
            }
            catch
            {
                // Optional metadata
            }

            var vendor = SafeString(() => (string)recorder.VendorId);
            var product = SafeString(() => (string)recorder.ProductId);
            var name = string.Join(" ", new[] { vendor, product }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (string.IsNullOrWhiteSpace(name))
                name = string.IsNullOrWhiteSpace(driveLetter) ? uniqueId : $"Optical Drive ({driveLetter})";

            var hasMedia = false;
            var isBlankOrWritable = false;
            var freeAudioSeconds = 0;
            var freeDataBytes = 0L;
            var mediaDescription = "No disc";

            var dataType = Type.GetTypeFromProgID("IMAPI2.MsftDiscFormat2Data");
            if (dataType is not null)
            {
                dataWriterObj = Activator.CreateInstance(dataType);
                if (dataWriterObj is not null)
                {
                    dynamic dataWriter = dataWriterObj;
                    try
                    {
                        if (dataWriter.IsCurrentMediaSupported(recorder))
                        {
                            dataWriter.Recorder = recorder;
                            hasMedia = true;
                            long freeSectors = 0;
                            try
                            {
                                freeSectors = Convert.ToInt64(dataWriter.FreeSectorsOnMedia);
                            }
                            catch
                            {
                                freeSectors = 0;
                            }

                            var heuristicallyBlank = false;
                            try
                            {
                                heuristicallyBlank = (bool)dataWriter.MediaHeuristicallyBlank;
                            }
                            catch
                            {
                                // Ignore
                            }

                            freeDataBytes = Math.Max(0, freeSectors) * ImapiDataSectorBytes;
                            freeAudioSeconds = (int)(Math.Max(0, freeSectors) / ImapiAudioSectorsPerSecond);
                            isBlankOrWritable = heuristicallyBlank || freeSectors > 0;
                            mediaDescription = isBlankOrWritable
                                ? (heuristicallyBlank ? "Blank writable disc" : "Writable disc")
                                : "Disc not writable";
                        }
                    }
                    catch
                    {
                        // No media or unsupported media in drive
                    }
                }
            }

            if (!hasMedia)
            {
                var audioType = Type.GetTypeFromProgID("IMAPI2.MsftDiscFormat2TrackAtOnce");
                if (audioType is not null)
                {
                    audioWriterObj = Activator.CreateInstance(audioType);
                    if (audioWriterObj is not null)
                    {
                        dynamic audioWriter = audioWriterObj;
                        try
                        {
                            if (audioWriter.IsCurrentMediaSupported(recorder))
                            {
                                audioWriter.Recorder = recorder;
                                hasMedia = true;
                                long freeSectors = 0;
                                try
                                {
                                    freeSectors = Convert.ToInt64(audioWriter.FreeSectorsOnMedia);
                                }
                                catch
                                {
                                    freeSectors = 0;
                                }

                                freeAudioSeconds = (int)(Math.Max(0, freeSectors) / ImapiAudioSectorsPerSecond);
                                freeDataBytes = Math.Max(0, freeSectors) * ImapiDataSectorBytes;
                                isBlankOrWritable = freeSectors > 0;
                                mediaDescription = isBlankOrWritable ? "Writable audio disc" : "Disc not writable";
                            }
                        }
                        catch
                        {
                            // No media
                        }
                    }
                }
            }

            return new BurnDrive(
                UniqueId: uniqueId,
                DriveLetter: driveLetter,
                Name: name,
                HasMedia: hasMedia,
                IsBlankOrWritable: isBlankOrWritable,
                FreeAudioSeconds: freeAudioSeconds,
                FreeDataBytes: freeDataBytes,
                MediaDescription: mediaDescription);
        }
        catch
        {
            return null;
        }
        finally
        {
            ReleaseCom(audioWriterObj);
            ReleaseCom(dataWriterObj);
            ReleaseCom(recorderObj);
        }
    }

    /// <summary>
    /// Decodes an audio file at <paramref name="path"/> to Red Book CD PCM (44100 Hz, 16-bit, stereo)
    /// and writes it to <paramref name="target"/>, zero-padding the end to an exact multiple of 2352 bytes.
    /// </summary>
    public static void DecodeToRedBookPcm(string path, Stream target, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(target);

        using WaveStream reader = path.EndsWith(".opus", StringComparison.OrdinalIgnoreCase)
            ? new OpusWaveStream(path)
            : new MediaFoundationReader(path);

        ISampleProvider sp = reader.ToSampleProvider();
        if (sp.WaveFormat.Channels == 1)
        {
            sp = new MonoToStereoSampleProvider(sp);
        }
        else if (sp.WaveFormat.Channels > 2)
        {
            var mux = new MultiplexingSampleProvider([sp], 2);
            mux.ConnectInputToOutput(0, 0);
            mux.ConnectInputToOutput(1, 1);
            sp = mux;
        }

        if (sp.WaveFormat.SampleRate != DiscBurnPlan.AudioSampleRate)
            sp = new WdlResamplingSampleProvider(sp, DiscBurnPlan.AudioSampleRate);

        var pcm16 = new SampleToWaveProvider16(sp);
        var buffer = new byte[DiscBurnPlan.AudioSectorBytes * 16];
        long totalWritten = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var read = pcm16.Read(buffer, 0, buffer.Length);
            if (read <= 0)
                break;

            target.Write(buffer, 0, read);
            totalWritten += read;
        }

        var paddedTotal = DiscBurnPlan.PadToAudioSector(totalWritten);
        var minBytes = (long)DiscBurnPlan.AudioSectorBytes * MinRedBookTrackSectors;
        if (totalWritten > 0 && paddedTotal < minBytes)
            paddedTotal = minBytes;

        var padding = paddedTotal - totalWritten;
        if (padding > 0)
        {
            var zeros = new byte[Math.Min(padding, DiscBurnPlan.AudioSectorBytes * 16)];
            while (padding > 0)
            {
                ct.ThrowIfCancellationRequested();
                var chunk = (int)Math.Min(padding, zeros.Length);
                target.Write(zeros, 0, chunk);
                padding -= chunk;
            }
        }
    }

    /// <summary>Burns <paramref name="tracks"/> to the optical drive identified by <paramref name="recorderId"/>.</summary>
    public static Task BurnAsync(
        string recorderId,
        BurnMode mode,
        IReadOnlyList<BurnTrack> tracks,
        bool ejectWhenDone,
        IProgress<(string Stage, double Fraction)>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recorderId);
        ArgumentNullException.ThrowIfNull(tracks);
        if (tracks.Count == 0)
            throw new ArgumentException("At least one track is required to burn a disc.", nameof(tracks));

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                BurnCore(recorderId, mode, tracks, ejectWhenDone, progress, ct);
                tcs.TrySetResult();
            }
            catch (OperationCanceledException oce)
            {
                tcs.TrySetCanceled(oce.CancellationToken);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "DiscBurner-STA",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static void BurnCore(
        string recorderId,
        BurnMode mode,
        IReadOnlyList<BurnTrack> tracks,
        bool ejectWhenDone,
        IProgress<(string Stage, double Fraction)>? progress,
        CancellationToken ct)
    {
        var recorderType = Type.GetTypeFromProgID("IMAPI2.MsftDiscRecorder2")
            ?? throw new PlatformNotSupportedException("IMAPI2 is not available on this system.");

        object? recorderObj = null;
        try
        {
            recorderObj = Activator.CreateInstance(recorderType)
                ?? throw new InvalidOperationException("Failed to create IMAPI2 disc recorder.");
            dynamic recorder = recorderObj;
            recorder.InitializeDiscRecorder(recorderId);

            if (mode == BurnMode.AudioCd)
                BurnAudioCd(recorder, tracks, progress, ct);
            else
                BurnDataCd(recorder, tracks, progress, ct);

            if (ejectWhenDone)
            {
                progress?.Report(("Ejecting disc...", 0.98));
                try
                {
                    recorder.EjectMedia();
                }
                catch
                {
                    // Eject failure should not fail a completed burn.
                }
            }

            progress?.Report(("Done", 1.0));
        }
        finally
        {
            ReleaseCom(recorderObj);
        }
    }

    private static void BurnAudioCd(
        dynamic recorder,
        IReadOnlyList<BurnTrack> tracks,
        IProgress<(string Stage, double Fraction)>? progress,
        CancellationToken ct)
    {
        var audioType = Type.GetTypeFromProgID("IMAPI2.MsftDiscFormat2TrackAtOnce")
            ?? throw new PlatformNotSupportedException("IMAPI2 Track-At-Once writer is not available.");

        var tempFiles = new List<string>(tracks.Count);
        object? audioWriterObj = null;
        var prepared = false;

        try
        {
            for (var i = 0; i < tracks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var track = tracks[i];
                if (string.IsNullOrWhiteSpace(track.LocalPath) || !File.Exists(track.LocalPath))
                    throw new FileNotFoundException($"Track file not found for '{track.Track.Title}'.", track.LocalPath);

                progress?.Report(($"Decoding {i + 1}/{tracks.Count}: {track.Track.Title}", (double)i / tracks.Count * 0.45));
                var tempPath = Path.Combine(Path.GetTempPath(), $"disctop-burn-{Guid.NewGuid():N}.pcm");
                tempFiles.Add(tempPath);

                using var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                DecodeToRedBookPcm(track.LocalPath, fs, ct);
            }

            audioWriterObj = Activator.CreateInstance(audioType)
                ?? throw new InvalidOperationException("Failed to create IMAPI2 Track-At-Once writer.");
            dynamic audioWriter = audioWriterObj;
            audioWriter.Recorder = recorder;
            audioWriter.ClientName = "Disctop";
            audioWriter.PrepareMedia();
            prepared = true;

            for (var i = 0; i < tempFiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(($"Burning track {i + 1}/{tempFiles.Count}...", 0.45 + ((double)i / tempFiles.Count) * 0.45));

                using var fs = new FileStream(tempFiles[i], FileMode.Open, FileAccess.Read, FileShare.Read);
                var comStream = new ComStream(fs);
                audioWriter.AddAudioTrack(comStream);
            }

            progress?.Report(("Finalizing audio CD...", 0.92));
            audioWriter.ReleaseMedia();
            prepared = false;
        }
        finally
        {
            if (prepared && audioWriterObj is not null)
            {
                try
                {
                    ((dynamic)audioWriterObj).ReleaseMedia();
                }
                catch
                {
                    // Best-effort cleanup
                }
            }

            ReleaseCom(audioWriterObj);

            foreach (var tempFile in tempFiles)
            {
                try
                {
                    if (File.Exists(tempFile))
                        File.Delete(tempFile);
                }
                catch
                {
                    // Ignore temp file cleanup errors
                }
            }
        }
    }

    private static void BurnDataCd(
        dynamic recorder,
        IReadOnlyList<BurnTrack> tracks,
        IProgress<(string Stage, double Fraction)>? progress,
        CancellationToken ct)
    {
        var fsiType = Type.GetTypeFromProgID("IMAPI2FS.MsftFileSystemImage")
            ?? throw new PlatformNotSupportedException("IMAPI2FS file system image is not available.");
        var dataType = Type.GetTypeFromProgID("IMAPI2.MsftDiscFormat2Data")
            ?? throw new PlatformNotSupportedException("IMAPI2 Data writer is not available.");

        object? fsiObj = null;
        object? resultObj = null;
        object? imageStreamObj = null;
        object? dataWriterObj = null;
        var openStreams = new List<FileStream>(tracks.Count);

        try
        {
            progress?.Report(("Staging files...", 0.1));
            fsiObj = Activator.CreateInstance(fsiType)
                ?? throw new InvalidOperationException("Failed to create IMAPI2FS file system image.");
            dynamic fsi = fsiObj;
            fsi.FileSystemsToCreate = FsiFileSystemIso9660 | FsiFileSystemJoliet;
            fsi.ChooseImageDefaults(recorder);
            fsi.VolumeName = "DISCTOP";

            var names = DiscBurnPlan.UniqueDataNames(tracks);
            dynamic root = fsi.Root;

            for (var i = 0; i < tracks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var track = tracks[i];
                if (string.IsNullOrWhiteSpace(track.LocalPath) || !File.Exists(track.LocalPath))
                    throw new FileNotFoundException($"Track file not found for '{track.Track.Title}'.", track.LocalPath);

                var fs = new FileStream(track.LocalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                openStreams.Add(fs);
                root.AddFile(names[i], new ComStream(fs));
            }

            ct.ThrowIfCancellationRequested();
            progress?.Report(("Creating disc image...", 0.3));
            resultObj = fsi.CreateResultImage();
            dynamic result = resultObj;
            imageStreamObj = result.ImageStream;

            ct.ThrowIfCancellationRequested();
            progress?.Report(("Burning data CD...", 0.5));
            dataWriterObj = Activator.CreateInstance(dataType)
                ?? throw new InvalidOperationException("Failed to create IMAPI2 Data writer.");
            dynamic dataWriter = dataWriterObj;
            dataWriter.Recorder = recorder;
            dataWriter.ClientName = "Disctop";
            dataWriter.Write(imageStreamObj);
        }
        finally
        {
            ReleaseCom(dataWriterObj);
            ReleaseCom(imageStreamObj);
            ReleaseCom(resultObj);
            ReleaseCom(fsiObj);

            foreach (var fs in openStreams)
            {
                try
                {
                    fs.Dispose();
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }

    private static string SafeString(Func<string> getter)
    {
        try
        {
            return (getter() ?? "").Trim();
        }
        catch
        {
            return "";
        }
    }

    private static void ReleaseCom(object? obj)
    {
        if (obj is not null && Marshal.IsComObject(obj))
        {
            try
            {
                Marshal.FinalReleaseComObject(obj);
            }
            catch
            {
                // Ignore release errors
            }
        }
    }

    private sealed class ComStream(Stream inner) : IStream
    {
        private readonly Stream _inner = inner;

        public void Read(byte[] pv, int cb, IntPtr pcbRead)
        {
            var read = _inner.Read(pv, 0, cb);
            if (pcbRead != IntPtr.Zero)
                Marshal.WriteInt32(pcbRead, read);
        }

        public void Write(byte[] pv, int cb, IntPtr pcbWritten)
        {
            _inner.Write(pv, 0, cb);
            if (pcbWritten != IntPtr.Zero)
                Marshal.WriteInt32(pcbWritten, cb);
        }

        public void Seek(long dlibMove, int dwOrigin, IntPtr plibNewPosition)
        {
            var pos = _inner.Seek(dlibMove, (SeekOrigin)dwOrigin);
            if (plibNewPosition != IntPtr.Zero)
                Marshal.WriteInt64(plibNewPosition, pos);
        }

        public void Stat(out System.Runtime.InteropServices.ComTypes.STATSTG pstatstg, int grfStatFlag)
        {
            pstatstg = new System.Runtime.InteropServices.ComTypes.STATSTG
            {
                type = 2, // STGTY_STREAM
                cbSize = _inner.Length,
            };
        }

        public void SetSize(long libNewSize) => _inner.SetLength(libNewSize);
        public void Commit(int grfCommitFlags) => _inner.Flush();
        public void Revert() => throw new NotSupportedException();
        public void LockRegion(long libOffset, long cb, int dwLockType) => throw new NotSupportedException();
        public void UnlockRegion(long libOffset, long cb, int dwLockType) => throw new NotSupportedException();
        public void Clone(out IStream ppstm) => throw new NotSupportedException();

        public void CopyTo(IStream pstm, long cb, IntPtr pcbRead, IntPtr pcbWritten)
        {
            var buffer = new byte[Math.Min(81920, Math.Max(1, (int)Math.Min(cb, int.MaxValue)))];
            long totalRead = 0;
            long totalWritten = 0;

            while (totalRead < cb)
            {
                var toRead = (int)Math.Min(buffer.Length, cb - totalRead);
                var read = _inner.Read(buffer, 0, toRead);
                if (read <= 0)
                    break;
                totalRead += read;
                pstm.Write(buffer, read, IntPtr.Zero);
                totalWritten += read;
            }

            if (pcbRead != IntPtr.Zero)
                Marshal.WriteInt64(pcbRead, totalRead);
            if (pcbWritten != IntPtr.Zero)
                Marshal.WriteInt64(pcbWritten, totalWritten);
        }
    }
}
