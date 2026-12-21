using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SubDub.Audio;

public sealed class Muxer(Ffmpeg ff, Options o)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const double Fade = 0.25; // giây, thời gian hạ/nâng tiếng gốc

    public async Task WriteAudioAsync(string voiceWav, string output, CancellationToken ct)
    {
        var ext = Path.GetExtension(output).ToLowerInvariant();
        if (ext == ".wav" && Math.Abs(o.VoiceGain - 1) < 1e-6)
        {
            File.Copy(voiceWav, output, true);
            return;
        }
        var codec = ext switch
        {
            ".mp3" => new[] { "-c:a", "libmp3lame", "-b:a", o.AudioBitrate },
            ".m4a" or ".aac" => ["-c:a", "aac", "-b:a", o.AudioBitrate],
            ".ogg" => ["-c:a", "libvorbis", "-q:a", "5"],
            ".flac" => ["-c:a", "flac"],
            _ => ["-c:a", "pcm_s16le"],
        };
        var args = new List<string> { "-hide_banner", "-v", "error", "-y", "-i", voiceWav };
        if (Math.Abs(o.VoiceGain - 1) > 1e-6) { args.Add("-af"); args.Add($"volume={o.VoiceGain.ToString("0.###", Inv)}"); }
        args.AddRange(codec);
        args.Add(output);
        await ProcessRunner.RunCheckedAsync(ff.FfmpegPath, args, ct: ct);
    }

    public async Task WriteVideoAsync(string video, string voiceWav, IReadOnlyList<SpeechInterval> speech,
        string output, string workDir, CancellationToken ct)
    {
        bool hasAudio = await ff.HasAudioAsync(video, ct);
        bool duck = hasAudio && !o.ReplaceAudio;
        var gain = o.VoiceGain.ToString("0.###", Inv);
        const string norm = "aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo";

        string graph = duck
            ? $"[0:a:0]{norm},asetnsamples=n=960:p=0,volume=eval=frame:volume='{BuildDuckExpression(speech)}'[bg];" +
              $"[1:a]{norm},volume={gain}[vo];" +
              "[bg][vo]amix=inputs=2:duration=first:dropout_transition=0:normalize=0[aout]"
            : $"[1:a]{norm},volume={gain}[aout]";

        var scriptPath = Path.Combine(workDir, "filter.txt");
        await File.WriteAllTextAsync(scriptPath, graph, new UTF8Encoding(false), ct);

        var args = new List<string> { "-hide_banner", "-v", "error", "-y", "-i", video, "-i", voiceWav };
        args.Add(await FfmpegMajorVersionAsync(ct) >= 7 ? "-/filter_complex" : "-filter_complex_script");
        args.Add(scriptPath);
        args.AddRange(["-map", "0:v?", "-map", "[aout]"]);
        if (o.KeepOriginalTrack && hasAudio) args.AddRange(["-map", "0:a:0"]);
        args.AddRange(["-c:v", "copy", "-c:a:0", "aac", "-b:a:0", o.AudioBitrate,
            "-metadata:s:a:0", "language=vie", "-metadata:s:a:0", "title=Thuyết minh",
            "-disposition:a:0", "default"]);
        if (o.KeepOriginalTrack && hasAudio)
            args.AddRange(["-c:a:1", "copy", "-metadata:s:a:1", "title=Tiếng gốc", "-disposition:a:1", "0"]);
        if (Path.GetExtension(output).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            args.AddRange(["-movflags", "+faststart"]);
        args.Add(output);

        await ProcessRunner.RunCheckedAsync(ff.FfmpegPath, args, ct: ct);
    }

    /// <summary>
    /// Biểu thức âm lượng cho tiếng gốc: 1.0 khi im lặng, <c>duck</c> khi có thuyết minh, chuyển mượt trong 0.25s.
    /// Các đoạn gần nhau được gộp để biểu thức gọn và tiếng gốc không "nhấp nhô".
    /// </summary>
    public string BuildDuckExpression(IReadOnlyList<SpeechInterval> speech)
    {
        var merged = new List<SpeechInterval>();
        foreach (var s in speech.OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && s.Start - merged[^1].End < 2 * Fade + 0.4)
                merged[^1] = merged[^1] with { End = Math.Max(merged[^1].End, s.End) };
            else
                merged.Add(s);
        }
        if (merged.Count == 0 || o.Duck >= 0.999) return "1";

        var k = (1 - o.Duck).ToString("0.###", Inv);
        var f = Fade.ToString("0.###", Inv);
        var sb = new StringBuilder($"1-{k}*(");
        for (int i = 0; i < merged.Count; i++)
        {
            if (i > 0) sb.Append('+');
            var a = merged[i].Start.ToString("0.###", Inv);
            var b = merged[i].End.ToString("0.###", Inv);
            sb.Append($"clip((t-{a})/{f}+1,0,1)*clip(({b}-t)/{f}+1,0,1)");
        }
        sb.Append(')');
        return sb.ToString();
    }

    private async Task<int> FfmpegMajorVersionAsync(CancellationToken ct)
    {
        var r = await ProcessRunner.RunCheckedAsync(ff.FfmpegPath, ["-hide_banner", "-version"], ct: ct);
        var m = Regex.Match(Encoding.UTF8.GetString(r.Stdout), @"ffmpeg version n?(\d+)\.");
        return m.Success ? int.Parse(m.Groups[1].Value, Inv) : 7; // bản build git (N-xxxxx) thường mới
    }
}
