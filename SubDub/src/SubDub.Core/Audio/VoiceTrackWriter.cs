namespace SubDub.Audio;

public sealed record PlacedClip(int CueIndex, string PcmPath, long Samples, double CueStart);

public sealed record SpeechInterval(double Start, double End);

public sealed record VoiceTrackResult(List<SpeechInterval> Intervals, double DurationSeconds, int DelayedCount, double MaxDelaySeconds);

/// <summary>
/// Ghi track giọng đọc thành WAV theo kiểu stream (không giữ cả track trong RAM).
/// Các câu không bao giờ chồng lên nhau: nếu câu trước còn đang đọc, câu sau lùi lại một chút
/// rồi tự khớp lại ở khoảng lặng kế tiếp.
/// </summary>
public static class VoiceTrackWriter
{
    public static VoiceTrackResult Write(string wavPath, IReadOnlyList<PlacedClip> clips, double minDurationSeconds)
    {
        const int sr = Ffmpeg.SampleRate;
        var intervals = new List<SpeechInterval>();
        long cursor = 0;
        int delayed = 0;
        double maxDelay = 0;
        var zeros = new byte[sr * 2]; // 1 giây im lặng

        using var fs = new FileStream(wavPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
        WriteHeader(fs, 0);

        foreach (var c in clips.OrderBy(c => c.CueStart))
        {
            long wanted = (long)Math.Round(c.CueStart * sr);
            long pos = Math.Max(wanted, cursor);
            if (pos - wanted > sr / 4)
            {
                delayed++;
                maxDelay = Math.Max(maxDelay, (pos - wanted) / (double)sr);
            }
            WriteSilence(fs, pos - cursor, zeros);
            using (var clip = File.OpenRead(c.PcmPath)) clip.CopyTo(fs);
            cursor = pos + c.Samples;
            intervals.Add(new SpeechInterval(pos / (double)sr, cursor / (double)sr));
        }

        long minSamples = (long)Math.Ceiling(minDurationSeconds * sr);
        if (minSamples > cursor)
        {
            WriteSilence(fs, minSamples - cursor, zeros);
            cursor = minSamples;
        }

        fs.Position = 0;
        WriteHeader(fs, cursor * 2);
        return new VoiceTrackResult(intervals, cursor / (double)sr, delayed, maxDelay);
    }

    private static void WriteSilence(Stream s, long samples, byte[] zeros)
    {
        long bytes = samples * 2;
        while (bytes > 0)
        {
            int n = (int)Math.Min(bytes, zeros.Length);
            s.Write(zeros, 0, n);
            bytes -= n;
        }
    }

    private static void WriteHeader(Stream s, long dataBytes)
    {
        const int sr = Ffmpeg.SampleRate;
        using var w = new BinaryWriter(s, System.Text.Encoding.ASCII, leaveOpen: true);
        uint data = (uint)Math.Min(dataBytes, uint.MaxValue - 36);
        w.Write("RIFF"u8);
        w.Write(36 + data);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);            // kích thước chunk fmt
        w.Write((short)1);      // PCM
        w.Write((short)1);      // mono
        w.Write(sr);
        w.Write(sr * 2);        // byte rate
        w.Write((short)2);      // block align
        w.Write((short)16);     // bit/sample
        w.Write("data"u8);
        w.Write(data);
    }
}
