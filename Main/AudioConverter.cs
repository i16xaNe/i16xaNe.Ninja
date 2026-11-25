using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;

namespace i16xaNe.Ninja;

/// <summary>
/// Turns any sound file Windows can read into the 16 bit PCM WAV the ExileApi sound player takes. The decoding is done by
/// Windows Media Foundation, which is part of Windows: MP3, M4A / AAC, WMA, FLAC, ALAC and other WAV kinds out of the box,
/// OGG / Opus / WebM when the Web Media Extensions (installed with Windows 10 and 11) are there.
/// Nothing here depends on ExileApi, so it can be tested on its own.
/// </summary>
internal static class AudioConverter
{
    /// <summary>File types offered for conversion. A WAV is converted only when it is not 16 bit PCM already.</summary>
    public static readonly string[] Extensions =
        [".wav", ".mp3", ".ogg", ".oga", ".opus", ".flac", ".m4a", ".aac", ".mp4", ".wma", ".webm", ".weba", ".3gp", ".amr", ".aif", ".aiff"];

    public static bool IsSupported(string path) => Array.Exists(Extensions, x => x.Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A WAV the sound player reads as it is: RIFF/WAVE with 16 bit integer PCM. Other WAV kinds (24 bit, float, ADPCM)
    /// go through the converter.
    /// </summary>
    public static bool IsPlainWav(string path) => PlainWavSeconds(path) != null;

    /// <summary>How long a plain WAV (see <see cref="IsPlainWav"/>) plays, in seconds; null when the file is not one.</summary>
    public static double? PlainWavSeconds(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[12];
            if (stream.Read(header) < 12 || !header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8)) return null;
            var end = 8L + BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            if (end < header.Length || end > stream.Length) return null;

            uint bytesPerSecond = 0;
            ushort bytesPerFrame = 0;
            Span<byte> chunk = stackalloc byte[8];
            Span<byte> format = stackalloc byte[16];
            while (stream.Position <= end - chunk.Length && stream.Read(chunk) == chunk.Length)
            {
                var size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
                var next = stream.Position + size + (size & 1);
                if (next > end) return null;
                if (chunk[..4].SequenceEqual("fmt "u8))
                {
                    if (size < 16 || stream.Read(format) < 16) return null;
                    var tag = BinaryPrimitives.ReadUInt16LittleEndian(format);
                    var channels = BinaryPrimitives.ReadUInt16LittleEndian(format[2..]);
                    var sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(format[4..]);
                    var bits = BinaryPrimitives.ReadUInt16LittleEndian(format[14..]);
                    // 1 is PCM; 0xFFFE (extensible) is checked no further, the converter takes it to be safe
                    if (tag != 1 || bits != 16) return null;
                    bytesPerSecond = BinaryPrimitives.ReadUInt32LittleEndian(format[8..]);
                    bytesPerFrame = BinaryPrimitives.ReadUInt16LittleEndian(format[12..]);
                    if (channels == 0 || sampleRate == 0 || bytesPerFrame != channels * 2 ||
                        bytesPerSecond != (long)sampleRate * bytesPerFrame) return null;
                }
                else if (chunk[..4].SequenceEqual("data"u8))
                {
                    // the format comes before the data in every valid file
                    return bytesPerFrame == 0 || size == 0 || size % bytesPerFrame != 0 ? null : size / (double)bytesPerSecond;
                }

                stream.Position = next;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Decodes <paramref name="source"/> and writes it as a 16 bit PCM WAV. A long file is cut at <paramref name="maxSeconds"/>
    /// with a short fade, so a whole song dropped into the folder does not play on every drop.
    /// </summary>
    /// <exception cref="Exception">The file cannot be read: an unknown format, a missing codec or a broken file</exception>
    public static void ToWav(string source, string target, double maxSeconds)
    {
        _ = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
        Check(MFStartup(MfVersion, 0), "start Media Foundation");
        IMFSourceReader reader = null;
        IMFMediaType wanted = null;
        IMFMediaType actual = null;
        try
        {
            Check(MFCreateSourceReaderFromURL(Path.GetFullPath(source), IntPtr.Zero, out reader), "open the file");
            Check(reader.SetStreamSelection(AllStreams, false), "select the sound");
            Check(reader.SetStreamSelection(FirstAudioStream, true), "select the sound");

            Check(MFCreateMediaType(out wanted), "describe the output");
            var audio = MediaTypeAudio;
            var pcm = AudioFormatPcm;
            Check(wanted.SetGUID(ref MtMajorType, ref audio), "describe the output");
            Check(wanted.SetGUID(ref MtSubtype, ref pcm), "describe the output");
            Check(wanted.SetUINT32(ref MtBitsPerSample, 16), "describe the output");
            Check(reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, wanted), "decode it");

            Check(reader.GetCurrentMediaType(FirstAudioStream, out actual), "decode it");
            Check(actual.GetUINT32(ref MtNumChannels, out var channels), "read the channels");
            Check(actual.GetUINT32(ref MtSamplesPerSecond, out var rate), "read the sample rate");
            Check(actual.GetUINT32(ref MtBitsPerSample, out var bits), "read the sample size");
            if (channels == 0 || rate == 0) throw new InvalidDataException("the file has no sound");
            // the header written below says 16 bit: a decoder that gave something else would end up as noise
            if (bits != 16) throw new InvalidDataException($"the decoder gave {bits} bit sound instead of 16 bit");

            var frame = (int)channels * 2;
            var limit = (long)(Math.Max(0.5, maxSeconds) * rate) * frame;
            using var pcmData = new MemoryStream();
            var buffer = Array.Empty<byte>();
            while (pcmData.Length < limit)
            {
                Check(reader.ReadSample(FirstAudioStream, 0, out _, out var flags, out _, out var sample), "decode it");

                // some decoders (HE-AAC in .m4a) find the real rate or channels only once they decode: the sample that comes
                // with the change is in the new format. Before any sound is kept the new format is simply taken; a change in
                // the middle would leave the header wrong for part of the sound, and the cue would play at the wrong speed
                if ((flags & CurrentMediaTypeChanged) != 0)
                {
                    Check(reader.GetCurrentMediaType(FirstAudioStream, out var changed), "decode it");
                    try
                    {
                        Check(changed.GetUINT32(ref MtNumChannels, out var newChannels), "read the channels");
                        Check(changed.GetUINT32(ref MtSamplesPerSecond, out var newRate), "read the sample rate");
                        if (newChannels != channels || newRate != rate)
                        {
                            if (pcmData.Length > 0 || newChannels == 0 || newRate == 0)
                            {
                                if (sample != null) Marshal.ReleaseComObject(sample);
                                throw new InvalidDataException("the format changes inside the file; save it as WAV or MP3");
                            }

                            channels = newChannels;
                            rate = newRate;
                            frame = (int)channels * 2;
                            limit = (long)(Math.Max(0.5, maxSeconds) * rate) * frame;
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(changed);
                    }
                }

                try
                {
                    if (sample != null)
                    {
                        Check(sample.ConvertToContiguousBuffer(out var media), "decode it");
                        try
                        {
                            Check(media.Lock(out var data, out _, out var length), "decode it");
                            try
                            {
                                if (buffer.Length < length) buffer = new byte[length];
                                Marshal.Copy(data, buffer, 0, length);
                                pcmData.Write(buffer, 0, (int)Math.Min(length, limit - pcmData.Length));
                            }
                            finally
                            {
                                media.Unlock();
                            }
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(media);
                        }
                    }
                }
                finally
                {
                    if (sample != null) Marshal.ReleaseComObject(sample);
                }

                if ((flags & EndOfStream) != 0) break;
            }

            var bytes = pcmData.GetBuffer();
            var size = (int)(pcmData.Length - pcmData.Length % frame);
            if (size == 0) throw new InvalidDataException("the file has no sound");
            if (pcmData.Length >= limit) FadeOut(bytes, size, (int)channels, (int)rate);
            WriteWav(target, bytes, size, (int)channels, (int)rate);
        }
        finally
        {
            if (actual != null) Marshal.ReleaseComObject(actual);
            if (wanted != null) Marshal.ReleaseComObject(wanted);
            if (reader != null) Marshal.ReleaseComObject(reader);
            MFShutdown();
        }
    }

    /// <summary>The last half second fades to silence, so a cut sound does not end in a click.</summary>
    private static void FadeOut(byte[] data, int size, int channels, int rate)
    {
        var frames = size / (channels * 2);
        var fade = Math.Min(frames, rate / 2);
        for (var i = 0; i < fade; i++)
        {
            var gain = (fade - i) / (double)fade;
            var frameStart = (frames - fade + i) * channels * 2;
            for (var c = 0; c < channels; c++)
            {
                var at = data.AsSpan(frameStart + c * 2, 2);
                BinaryPrimitives.WriteInt16LittleEndian(at, (short)(BinaryPrimitives.ReadInt16LittleEndian(at) * gain));
            }
        }
    }

    private static void WriteWav(string target, byte[] data, int size, int channels, int rate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
        var temporary = target + ".part";
        using (var file = File.Create(temporary))
        using (var writer = new BinaryWriter(file))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + size);
            writer.Write("WAVE"u8);
            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)channels);
            writer.Write(rate);
            writer.Write(rate * channels * 2);
            writer.Write((short)(channels * 2));
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(size);
            writer.Write(data, 0, size);
        }

        File.Move(temporary, target, true);
    }

    private static void Check(int hresult, string step)
    {
        if (hresult < 0) throw new InvalidDataException($"unable to {step} (0x{hresult:X8}){HintFor(hresult)}");
    }

    private static string HintFor(int hresult) => unchecked((uint)hresult) switch
    {
        0xC00D36C4 => ": this format is not supported by Windows on this computer",
        0xC00D5212 => ": no codec for this format is installed",
        _ => "",
    };

    #region Media Foundation

    private const int MfVersion = 0x00020070;
    private const int CoInitMultithreaded = 0;
    private const int AllStreams = unchecked((int)0xFFFFFFFE);
    private const int FirstAudioStream = unchecked((int)0xFFFFFFFD);
    private const int EndOfStream = 0x2;

    /// <summary>MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED: the decoder switched to another format.</summary>
    private const int CurrentMediaTypeChanged = 0x20;

    private static Guid MtMajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static Guid MtSubtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static Guid MtBitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static Guid MtNumChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static Guid MtSamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MediaTypeAudio = new("73647561-0000-0010-8000-00AA00389B71");
    private static readonly Guid AudioFormatPcm = new("00000001-0000-0010-8000-00AA00389B71");

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, int coInit);

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(int version, int flags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMediaType(out IMFMediaType mediaType);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
    private static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader reader);

    // The interfaces list every method up to the last one used, in the order of the Windows headers: COM calls go by position.
    // Methods that are never called are placeholders that only keep their place.

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] out bool selected);
        [PreserveSig] int SetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
        [PreserveSig] int GetNativeMediaType(int stream, int index, out IMFMediaType mediaType);
        [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType mediaType);
        [PreserveSig] int SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType mediaType);
        void SetCurrentPosition();
        [PreserveSig] int ReadSample(int stream, int controlFlags, out int actualStream, out int streamFlags, out long timestamp, out IMFSample sample);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType
    {
        // IMFAttributes
        void GetItem();
        void GetItemType();
        void CompareItem();
        void Compare();
        [PreserveSig] int GetUINT32(ref Guid key, out int value);
        void GetUINT64();
        void GetDouble();
        void GetGUID();
        void GetStringLength();
        void GetString();
        void GetAllocatedString();
        void GetBlobSize();
        void GetBlob();
        void GetAllocatedBlob();
        void GetUnknown();
        void SetItem();
        void DeleteItem();
        void DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid key, int value);
        void SetUINT64();
        void SetDouble();
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample
    {
        // IMFAttributes
        void GetItem();
        void GetItemType();
        void CompareItem();
        void Compare();
        void GetUINT32();
        void GetUINT64();
        void GetDouble();
        void GetGUID();
        void GetStringLength();
        void GetString();
        void GetAllocatedString();
        void GetBlobSize();
        void GetBlob();
        void GetAllocatedBlob();
        void GetUnknown();
        void SetItem();
        void DeleteItem();
        void DeleteAllItems();
        void SetUINT32();
        void SetUINT64();
        void SetDouble();
        void SetGUID();
        void SetString();
        void SetBlob();
        void SetUnknown();
        void LockStore();
        void UnlockStore();
        void GetCount();
        void GetItemByIndex();
        void CopyAllItems();

        // IMFSample
        void GetSampleFlags();
        void SetSampleFlags();
        void GetSampleTime();
        void SetSampleTime();
        void GetSampleDuration();
        void SetSampleDuration();
        void GetBufferCount();
        void GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
    }

    #endregion
}
