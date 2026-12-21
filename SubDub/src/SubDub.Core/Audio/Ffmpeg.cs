using System.Globalization;
using System.Text.Json;

namespace SubDub.Audio;

public sealed class Ffmpeg(string ffmpeg, string ffprobe)
{
    public const int SampleRate = 24000; // giọng đọc: mono 16-bit 24 kHz

    public string FfmpegPath => ffmpeg;

    public async Task EnsureAvailableAsync()
    {
        await ProcessRunner.RunCheckedAsync(ffmpeg, ["-hide_banner", "-version"]);
        await ProcessRunner.RunCheckedAsync(ffprobe, ["-hide_banner", "-version"]);
    }

    /// <summary>
    /// Giải mã clip TTS thành PCM s16le mono 24 kHz, cắt khoảng lặng đầu/cuối,
    /// tùy chọn tăng tốc bằng atempo.
    /// </summary>
    public async Task<byte[]> DecodeClipAsync(string input, double tempo, CancellationToken ct)
    {
        var filter = "silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.02," +
                     "areverse,silenceremove=start_periods=1:start_threshold=-50dB:start_silence=0.05,areverse";
        if (tempo > 1.001)
            filter += ",atempo=" + Math.Min(tempo, 2.0).ToString("0.###", CultureInfo.InvariantCulture);

        var r = await ProcessRunner.RunCheckedAsync(ffmpeg,
        [
            "-hide_banner", "-v", "error", "-i", input,
            "-af", filter,
            "-ac", "1", "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
            "-f", "s16le", "pipe:1"
        ], ct: ct);
        return r.Stdout;
    }

    public async Task<double?> GetDurationAsync(string file, CancellationToken ct)
    {
        var r = await ProcessRunner.RunCheckedAsync(ffprobe,
            ["-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1:nk=1", file], ct: ct);
        var s = System.Text.Encoding.UTF8.GetString(r.Stdout).Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    public async Task<bool> HasAudioAsync(string file, CancellationToken ct)
    {
        var r = await ProcessRunner.RunCheckedAsync(ffprobe,
            ["-v", "error", "-select_streams", "a", "-show_entries", "stream=index", "-of", "json", file], ct: ct);
        using var doc = JsonDocument.Parse(r.Stdout);
        return doc.RootElement.TryGetProperty("streams", out var s) && s.GetArrayLength() > 0;
    }
}
