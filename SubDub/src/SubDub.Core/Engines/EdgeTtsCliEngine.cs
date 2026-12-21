using System.Globalization;

namespace SubDub.Engines;

/// <summary>
/// Gọi lệnh edge-tts của Python (pip install -U edge-tts). Dùng khi client C# bị Microsoft chặn:
/// thư viện Python thường được cập nhật nhanh sau mỗi lần thay đổi.
/// </summary>
public sealed class EdgeTtsCliEngine(string exe, string voice, string rate, string pitch) : ITtsEngine
{
    private readonly double _baseRate = double.Parse(rate.Trim().TrimEnd('%'), CultureInfo.InvariantCulture) / 100.0;

    public string Extension => ".mp3";
    public string CacheId => $"edge|{voice}|{pitch}|{_baseRate:0.###}"; // dùng chung cache với engine edge
    public int DefaultConcurrency => 4;

    public async Task SynthesizeAsync(string text, double speed, string outPath, CancellationToken ct)
    {
        var pct = Math.Clamp((int)Math.Round(((1 + _baseRate) * speed - 1) * 100), -50, 100);
        var rateArg = (pct >= 0 ? "+" : "") + pct.ToString(CultureInfo.InvariantCulture) + "%";
        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                await ProcessRunner.RunCheckedAsync(exe,
                [
                    "--voice", voice, $"--rate={rateArg}", $"--pitch={pitch}",
                    "--text", text, "--write-media", outPath
                ], ct: ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                last = ex;
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), ct);
            }
        }
        throw last!;
    }
}
