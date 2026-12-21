using System.Diagnostics;
using SubDub.Audio;
using SubDub.Engines;

namespace SubDub;

public enum DubStage { Preparing, Synthesizing, Writing, Muxing, Done }

public sealed record DubProgress(DubStage Stage, int Done, int Total);

public sealed record DubResult(string Output, int Cues, int Failed, int SpedUp, int Delayed, double MaxDelay, TimeSpan Elapsed);

/// <summary>Toàn bộ quy trình: đọc phụ đề → tổng hợp → ghép track → xuất MP3/video. Dùng chung cho CLI và GUI.</summary>
public sealed class DubPipeline(Options o, Action<string>? log = null, IProgress<DubProgress>? progress = null)
{
    private void Log(string s) => log?.Invoke(s);

    public static ITtsEngine CreateEngine(Options o) => o.Engine switch
    {
        EngineKind.Edge => new EdgeTtsEngine(o.Voice, o.Rate, o.Pitch, o.EdgeVersion),
        EngineKind.EdgeCli => new EdgeTtsCliEngine(o.EdgeCli, o.Voice, o.Rate, o.Pitch),
        _ => new PiperEngine(o.PiperExe, o.PiperModel!, o.PiperSpeaker, o.PiperLengthScale),
    };

    public async Task<DubResult> RunAsync(CancellationToken ct)
    {
        o.Validate();
        var sw = Stopwatch.StartNew();
        progress?.Report(new DubProgress(DubStage.Preparing, 0, 0));

        var ff = new Ffmpeg(o.Ffmpeg, o.Ffprobe);
        await ff.EnsureAvailableAsync();
        var engine = CreateEngine(o);

        var cues = Srt.Load(o.Srt!);
        var spoken = cues.Count(c => c.Text.Length > 0);
        Log($"Phụ đề: {cues.Count} câu ({spoken} câu có nội dung). Engine: {o.Engine}");

        var workDir = Path.Combine(o.CacheDir, "work-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);
        try
        {
            var dubber = new Dubber(engine, ff, o, log, progress);
            var clips = await dubber.RenderAsync(cues, workDir, ct);

            progress?.Report(new DubProgress(DubStage.Writing, spoken, spoken));
            double minLen = cues.Count > 0 ? cues.Max(c => c.End.TotalSeconds) : 0;
            if (o.Video is not null && !o.AudioOnly)
                minLen = Math.Max(minLen, await ff.GetDurationAsync(o.Video, ct) ?? 0);

            var voiceWav = Path.Combine(workDir, "voice.wav");
            var track = VoiceTrackWriter.Write(voiceWav, clips, minLen);
            Log($"Track giọng đọc: {TimeSpan.FromSeconds(track.DurationSeconds):hh\\:mm\\:ss}, " +
                $"{dubber.SpedUp} câu được tăng tốc, {track.DelayedCount} câu lùi nhẹ (tối đa {track.MaxDelaySeconds:0.0}s).");

            var outDir = Path.GetDirectoryName(Path.GetFullPath(o.Output!));
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            progress?.Report(new DubProgress(DubStage.Muxing, spoken, spoken));
            var muxer = new Muxer(ff, o);
            if (o.AudioOnly)
            {
                Log("Đang xuất file âm thanh...");
                await muxer.WriteAudioAsync(voiceWav, o.Output!, ct);
            }
            else
            {
                Log("Đang ghép vào video...");
                await muxer.WriteVideoAsync(o.Video!, voiceWav, track.Intervals, o.Output!, workDir, ct);
            }

            progress?.Report(new DubProgress(DubStage.Done, spoken, spoken));
            Log($"Xong: {o.Output} ({sw.Elapsed:mm\\:ss})");
            return new DubResult(o.Output!, spoken, dubber.Failed, dubber.SpedUp, track.DelayedCount, track.MaxDelaySeconds, sw.Elapsed);
        }
        finally
        {
            try { Directory.Delete(workDir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>Tổng hợp một câu mẫu ra file WAV (để nghe thử giọng).</summary>
    public static async Task<string> PreviewAsync(Options o, string text, CancellationToken ct)
    {
        var engine = CreateEngine(o);
        var ff = new Ffmpeg(o.Ffmpeg, o.Ffprobe);
        var dir = Path.Combine(Path.GetTempPath(), "subdub-preview");
        Directory.CreateDirectory(dir);
        var raw = Path.Combine(dir, "preview" + engine.Extension);
        var wav = Path.Combine(dir, $"preview-{Guid.NewGuid():N}.wav");
        await engine.SynthesizeAsync(text, 1.0, raw, ct);
        await ProcessRunner.RunCheckedAsync(o.Ffmpeg,
            ["-hide_banner", "-v", "error", "-y", "-i", raw, "-ac", "1", "-ar", "24000", "-c:a", "pcm_s16le", wav], ct: ct);
        return wav;
    }
}
