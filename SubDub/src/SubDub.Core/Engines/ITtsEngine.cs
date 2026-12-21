namespace SubDub.Engines;

public interface ITtsEngine
{
    /// <summary>Đuôi file engine xuất ra (.mp3 / .wav).</summary>
    string Extension { get; }

    /// <summary>Chuỗi định danh cấu hình (giọng, model...) dùng làm khóa cache.</summary>
    string CacheId { get; }

    /// <summary>Số câu nên xử lý song song mặc định.</summary>
    int DefaultConcurrency { get; }

    /// <summary>
    /// Tổng hợp <paramref name="text"/> ra <paramref name="outPath"/>.
    /// <paramref name="speed"/> = 1.0 là tốc độ thường; 1.3 = nhanh hơn 30%.
    /// </summary>
    Task SynthesizeAsync(string text, double speed, string outPath, CancellationToken ct);
}
