using System;
using System.IO;
using System.Text;

namespace HelloVSRG.Core;

/// <summary>
/// 纯 C# 音频时长探测：只读文件头 / Ogg 尾页，不创建 Godot AudioStream。
///
/// 曲库扫描运行在线程池线程上，而 AudioStreamMP3/OggVorbis.LoadFromFile
/// 在后台线程创建引擎对象会触发原生崩溃。这里用最小解析覆盖 osu 常见的
/// mp3 / ogg / wav；解析失败返回 0，不影响歌曲出现在曲库里。
/// </summary>
public static class AudioDurationProbe
{
    public static double TryGetSeconds(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return 0;

        try
        {
            if (!File.Exists(path)) return 0;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> head = stackalloc byte[16];
            int read = stream.Read(head);
            if (read < 4) return 0;

            if (read >= 12
                && head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F'
                && head[8] == 'W' && head[9] == 'A' && head[10] == 'V' && head[11] == 'E')
            {
                return ReadWav(stream);
            }

            if (head[0] == 'O' && head[1] == 'g' && head[2] == 'g' && head[3] == 'S')
                return ReadOgg(stream);

            if ((head[0] == 'I' && head[1] == 'D' && head[2] == '3') || HasMpegSync(head, read))
            {
                return ReadMp3(stream);
            }

            return 0;
        }
        catch
        {
            return 0;
        }
    }

    private static bool HasMpegSync(ReadOnlySpan<byte> data, int length)
    {
        for (int i = 0; i + 1 < length; i++)
        {
            if (data[i] == 0xFF && (data[i + 1] & 0xE0) == 0xE0) return true;
        }
        return false;
    }

    // ---------- WAV ----------

    private static double ReadWav(FileStream stream)
    {
        stream.Position = 12;
        Span<byte> chunkHeader = stackalloc byte[8];
        Span<byte> fmt = stackalloc byte[16];
        long byteRate = 0;
        long dataSize = 0;

        while (stream.Position + 8 <= stream.Length)
        {
            if (stream.Read(chunkHeader) != 8) break;
            string id = Encoding.ASCII.GetString(chunkHeader[..4]);
            uint size = ReadUInt32(chunkHeader[4..8]);
            long dataStart = stream.Position;

            if (id == "fmt " && size >= 16)
            {
                if (stream.Read(fmt) >= 16)
                {
                    ushort channels = ReadUInt16(fmt[2..4]);
                    uint sampleRate = ReadUInt32(fmt[4..8]);
                    byteRate = ReadUInt32(fmt[8..12]);
                    ushort blockAlign = ReadUInt16(fmt[12..14]);
                    ushort bits = ReadUInt16(fmt[14..16]);

                    // 某些 WAV 的 byteRate 写 0，用采样率 × 块对齐兜底。
                    if (byteRate <= 0 && sampleRate > 0 && blockAlign > 0)
                        byteRate = (long)sampleRate * blockAlign;
                    if (byteRate <= 0 && sampleRate > 0 && channels > 0 && bits > 0)
                        byteRate = (long)sampleRate * channels * ((bits + 7) / 8);
                }
            }
            else if (id == "data")
            {
                dataSize = size;
                // data 之后通常就是音频本体，不必继续解析。
                if (byteRate > 0) break;
            }

            long next = dataStart + size + (size & 1);
            if (next <= dataStart || next > stream.Length) break;
            stream.Position = next;
        }

        if (byteRate <= 0 || dataSize <= 0) return 0;
        return (double)dataSize / byteRate;
    }

    // ---------- Ogg Vorbis ----------

    private static double ReadOgg(FileStream stream)
    {
        stream.Position = 0;
        byte[] first = new byte[(int)Math.Min(stream.Length, 64 * 1024)];
        int read = stream.Read(first, 0, first.Length);
        if (read < 28) return 0;

        int sampleRate = ReadVorbisSampleRate(first, read);
        if (sampleRate <= 0) return 0;

        // 从文件尾找最后一个 OggS 页，granule position 就是总采样数。
        long tailStart = Math.Max(0, stream.Length - 96 * 1024);
        int tailLength = (int)(stream.Length - tailStart);
        byte[] tail = new byte[tailLength];
        stream.Position = tailStart;
        int tailRead = 0;
        while (tailRead < tailLength)
        {
            int n = stream.Read(tail, tailRead, tailLength - tailRead);
            if (n <= 0) break;
            tailRead += n;
        }

        for (int i = tailRead - 27; i >= 0; i--)
        {
            if (tail[i] != 'O' || tail[i + 1] != 'g' || tail[i + 2] != 'g' || tail[i + 3] != 'S')
                continue;

            long granule = ReadInt64(tail.AsSpan(i + 6, 8));
            if (granule > 0)
                return (double)granule / sampleRate;
        }

        return 0;
    }

    private static int ReadVorbisSampleRate(byte[] data, int length)
    {
        for (int i = 0; i + 16 <= length; i++)
        {
            // 第一个 packet: 0x01 "vorbis"，sample_rate 在 packet 偏移 12。
            if (data[i] != 0x01
                || data[i + 1] != 'v' || data[i + 2] != 'o' || data[i + 3] != 'r'
                || data[i + 4] != 'b' || data[i + 5] != 'i' || data[i + 6] != 's')
                continue;

            int rate = (int)ReadUInt32(data.AsSpan(i + 12, 4));
            if (rate is >= 8000 and <= 192000) return rate;
        }

        return 0;
    }

    // ---------- MP3 ----------

    private static readonly int[][] Mpeg1Bitrates =
    {
        new[] { 0, 32, 64, 96, 128, 160, 192, 224, 256, 288, 320, 352, 384, 416, 448 }, // Layer I
        new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384 },    // Layer II
        new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 },     // Layer III
    };

    private static readonly int[][] Mpeg2Bitrates =
    {
        new[] { 0, 32, 48, 56, 64, 80, 96, 112, 128, 144, 160, 176, 192, 224, 256 }, // Layer I
        new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 },      // Layer II
        new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 },      // Layer III
    };

    private static readonly int[] Mpeg1Rates = { 44100, 48000, 32000 };
    private static readonly int[] Mpeg2Rates = { 22050, 24000, 16000 };
    private static readonly int[] Mpeg25Rates = { 11025, 12000, 8000 };

    private static double ReadMp3(FileStream stream)
    {
        long audioStart = SkipId3v2(stream);
        long audioEnd = stream.Length;
        if (audioEnd >= 128)
        {
            Span<byte> tag = stackalloc byte[3];
            stream.Position = audioEnd - 128;
            if (stream.Read(tag) == 3 && tag[0] == 'T' && tag[1] == 'A' && tag[2] == 'G')
                audioEnd -= 128;
        }

        if (audioStart >= audioEnd) return 0;

        int probeLength = (int)Math.Min(audioEnd - audioStart, 64 * 1024);
        byte[] probe = new byte[probeLength];
        stream.Position = audioStart;
        int read = 0;
        while (read < probeLength)
        {
            int n = stream.Read(probe, read, probeLength - read);
            if (n <= 0) break;
            read += n;
        }
        if (read < 4) return 0;

        for (int i = 0; i + 4 <= read; i++)
        {
            if (!TryParseMpegHeader(probe.AsSpan(i, 4), out int version, out int layer,
                    out int bitrateKbps, out int sampleRate, out bool padding, out bool mono))
                continue;

            int samplesPerFrame = layer == 1 ? 384 : layer == 3 && version != 1 ? 576 : 1152;
            int sideInfo = version == 1 ? (mono ? 17 : 32) : (mono ? 9 : 17);

            // Xing/Info（CBR 也可能带帧数）或 VBRI 头。
            int xing = IndexOf(probe, i + 4, Math.Min(read, i + 512), "Xing"u8);
            if (xing < 0) xing = IndexOf(probe, i + 4, Math.Min(read, i + 512), "Info"u8);
            if (xing >= 0 && xing + 16 <= read)
            {
                uint flags = ReadUInt32BE(probe.AsSpan(xing + 4, 4));
                if ((flags & 1) != 0)
                {
                    int framesOffset = xing + 8;
                    if (framesOffset + 4 <= read)
                    {
                        uint frames = ReadUInt32BE(probe.AsSpan(framesOffset, 4));
                        if (frames > 0 && sampleRate > 0)
                            return (double)frames * samplesPerFrame / sampleRate;
                    }
                }
            }

            int vbri = IndexOf(probe, i + 4, Math.Min(read, i + 512), "VBRI"u8);
            if (vbri >= 0 && vbri + 18 <= read)
            {
                uint frames = ReadUInt32BE(probe.AsSpan(vbri + 14, 4));
                if (frames > 0 && sampleRate > 0)
                    return (double)frames * samplesPerFrame / sampleRate;
            }

            if (bitrateKbps <= 0 || sampleRate <= 0) return 0;
            double bytes = audioEnd - audioStart;
            return bytes * 8.0 / (bitrateKbps * 1000.0);
        }

        return 0;
    }

    private static long SkipId3v2(FileStream stream)
    {
        stream.Position = 0;
        Span<byte> header = stackalloc byte[10];
        if (stream.Read(header) != 10) return 0;
        if (header[0] != 'I' || header[1] != 'D' || header[2] != '3') return 0;

        int size = (header[6] & 0x7F) << 21
                 | (header[7] & 0x7F) << 14
                 | (header[8] & 0x7F) << 7
                 | (header[9] & 0x7F);
        long result = 10 + size;
        if ((header[5] & 0x10) != 0) result += 10; // v2.4 footer
        return result < stream.Length ? result : 0;
    }

    private static bool TryParseMpegHeader(ReadOnlySpan<byte> h, out int version, out int layer,
        out int bitrateKbps, out int sampleRate, out bool padding, out bool mono)
    {
        version = 0;
        layer = 0;
        bitrateKbps = 0;
        sampleRate = 0;
        padding = false;
        mono = false;

        if (h.Length < 4 || h[0] != 0xFF || (h[1] & 0xE0) != 0xE0) return false;

        int versionBits = (h[1] >> 3) & 0x03;
        if (versionBits == 1) return false; // reserved
        version = versionBits == 3 ? 1 : versionBits == 2 ? 2 : 25;

        int layerBits = (h[1] >> 1) & 0x03;
        if (layerBits == 0) return false;
        layer = layerBits == 3 ? 1 : layerBits == 2 ? 2 : 3;

        int bitrateIndex = (h[2] >> 4) & 0x0F;
        int sampleRateIndex = (h[2] >> 2) & 0x03;
        if (bitrateIndex == 0 || bitrateIndex == 15 || sampleRateIndex == 3) return false;

        var rates = version == 1 ? Mpeg1Rates : version == 2 ? Mpeg2Rates : Mpeg25Rates;
        sampleRate = rates[sampleRateIndex];

        var table = version == 1 ? Mpeg1Bitrates : Mpeg2Bitrates;
        bitrateKbps = table[layer - 1][bitrateIndex];

        padding = ((h[2] >> 1) & 0x01) != 0;
        mono = ((h[3] >> 6) & 0x03) == 3;
        return bitrateKbps > 0 && sampleRate > 0;
    }

    private static int IndexOf(byte[] haystack, int start, int end, ReadOnlySpan<byte> needle)
    {
        if (end > haystack.Length) end = haystack.Length;
        for (int i = Math.Max(0, start); i + needle.Length <= end; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        }
        return -1;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data)
        => (ushort)(data[0] | data[1] << 8);

    private static uint ReadUInt32(ReadOnlySpan<byte> data)
        => (uint)(data[0] | data[1] << 8 | data[2] << 16 | data[3] << 24);

    private static uint ReadUInt32BE(ReadOnlySpan<byte> data)
        => (uint)(data[3] | data[2] << 8 | data[1] << 16 | data[0] << 24);

    private static long ReadInt64(ReadOnlySpan<byte> data)
    {
        ulong value = 0;
        for (int i = 7; i >= 0; i--) value = (value << 8) | data[i];
        return (long)value;
    }
}
