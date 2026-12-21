using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SubDub.Audio;
using SubDub.Engines;

namespace SubDub;

/// <summary>Tổng hợp từng câu phụ đề và co giãn để vừa khoảng thời gian của nó.</summary>
public sealed class Dubber(ITtsEngine engine, Ffmpeg ff, Options o,
    Action<string>? log = null, IProgress<DubProgress>? progress = null)
{
    private void Log(string s) => log?.Invoke(s);

    private const double Gap = 0.08;       // khoảng nghỉ tối thiểu trước câu kế tiếp (giây)
    private const double TailAllow = 1.5;  // câu cuối được phép dài thêm (giây)

    public int Failed { get; private set; }
    public int SpedUp { get; private set; }

    public async Task<List<PlacedClip>> RenderAsync(List<Cue> allCues, string workDir, CancellationToken ct)
    {
        var cues = allCues.Where(c => c.Text.Length > 0).ToList();
        Directory.CreateDirectory(o.CacheDir);
        var results = new PlacedClip?[cues.Count];
        var errors = new System.Collections.Concurrent.ConcurrentDictionary<int, string>();
        int done = 0, spedUp = 0;
        var concurrency = o.Concurrency > 0 ? o.Concurrency : engine.DefaultConcurrency;

        async Task ProcessAsync(int i, CancellationToken token)
        {
            var cue = cues[i];
            var nextStart = i + 1 < cues.Count ? cues[i + 1].Start.TotalSeconds : cue.End.TotalSeconds + TailAllow;
            var slot = Math.Max(nextStart - cue.Start.TotalSeconds - Gap, (cue.End - cue.Start).TotalSeconds);
            slot = Math.Max(slot, 0.3);
            try
            {
                var (pcm, fast) = await RenderCueAsync(cue.Text, slot, token);
                var path = Path.Combine(workDir, $"{i:D6}.pcm");
                await File.WriteAllBytesAsync(path, pcm, token);
                results[i] = new PlacedClip(cue.Index, path, pcm.Length / 2, cue.Start.TotalSeconds);
                errors.TryRemove(i, out _);
                if (fast) Interlocked.Increment(ref spedUp);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                errors[i] = $"  Câu #{cue.Index} ({cue.Start:hh\\:mm\\:ss}) \"{Short(cue.Text)}\": {ex.Message}";
            }
        }

        // Lượt 1: song song.
        await Parallel.ForEachAsync(Enumerable.Range(0, cues.Count),
            new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct },
            async (i, token) =>
            {
                await ProcessAsync(i, token);
                var n = Interlocked.Increment(ref done);
                progress?.Report(new DubProgress(DubStage.Synthesizing, n - errors.Count, cues.Count));
            });

        // Lượt 2: câu lỗi được thử lại từng câu một sau khi nghỉ, vì lỗi thường do dịch vụ giới hạn tốc độ.
        // Bỏ qua nếu không câu nào thành công (thường là mất mạng / sai cấu hình, thử lại chỉ tốn thời gian).
        if (!errors.IsEmpty && errors.Count < cues.Count)
        {
            var retry = errors.Keys.Order().ToList();
            Log($"{retry.Count} câu lỗi, nghỉ 10 giây rồi thử lại từng câu một...");
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            foreach (var i in retry)
            {
                await ProcessAsync(i, ct);
                progress?.Report(new DubProgress(DubStage.Synthesizing, cues.Count - errors.Count, cues.Count));
            }
            Log(errors.IsEmpty ? "Thử lại thành công toàn bộ." : $"Sau khi thử lại còn {errors.Count} câu lỗi.");
        }

        Failed = errors.Count;
        SpedUp = spedUp;
        if (!errors.IsEmpty)
        {
            Log($"Cảnh báo: {errors.Count} câu lỗi, bị bỏ qua (bấm chạy lại: các câu đã xong được lấy từ cache):");
            var list = errors.OrderBy(e => e.Key).Select(e => e.Value).ToList();
            foreach (var e in list.Take(10)) Log(e);
            if (list.Count > 10) Log($"  ... và {list.Count - 10} câu khác");
        }
        if (cues.Count > 0 && errors.Count == cues.Count)
            throw new InvalidOperationException("Không tổng hợp được câu nào. Xem lỗi phía trên.");

        return results.Where(r => r is not null).Select(r => r!).ToList();
    }

    private static string Short(string s) => s.Length <= 40 ? s : s[..37] + "...";

    private async Task<(byte[] Pcm, bool SpedUp)> RenderCueAsync(string text, double slot, CancellationToken ct)
    {
        var raw = await SynthCachedAsync(text, 1.0, ct);
        var pcm = await ff.DecodeClipAsync(raw, 1.0, ct);
        var dur = Seconds(pcm);
        if (dur <= slot * 1.02) return (pcm, false);

        // 1) Đọc lại bằng tốc độ của engine (tự nhiên hơn kéo nhanh audio).
        var speed = Math.Min(Math.Ceiling(dur / slot * 1.04 * 20) / 20, o.MaxSpeed); // bước 0.05 để cache hiệu quả
        raw = await SynthCachedAsync(text, speed, ct);
        var pcm2 = await ff.DecodeClipAsync(raw, 1.0, ct);
        var dur2 = Seconds(pcm2);
        if (dur2 <= slot * 1.02 || dur2 <= dur / o.MaxSpeed * 1.01) return (pcm2, true);

        // 2) Engine không nhanh đủ: bù bằng atempo, nhưng tổng mức tăng tốc không vượt --max-speed.
        var tempo = Math.Min(dur2 / slot, dur2 * o.MaxSpeed / dur);
        if (tempo > 1.01) pcm2 = await ff.DecodeClipAsync(raw, tempo, ct);
        return (pcm2, true);
    }

    private async Task<string> SynthCachedAsync(string text, double speed, CancellationToken ct)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{engine.CacheId}|{speed.ToString("0.00", CultureInfo.InvariantCulture)}|{text}")))[..32];
        var path = Path.Combine(o.CacheDir, key + engine.Extension);
        if (File.Exists(path) && new FileInfo(path).Length > 0) return path;

        var tmp = Path.Combine(o.CacheDir, $"{key}.{Guid.NewGuid():N}.part{engine.Extension}");
        try
        {
            await engine.SynthesizeAsync(text, speed, tmp, ct);
            File.Move(tmp, path, true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        return path;
    }

    private static double Seconds(byte[] pcm) => pcm.Length / 2.0 / Ffmpeg.SampleRate;
}
