using System.Globalization;
using System.Text.Json.Nodes;

namespace SubDub.Engines;

/// <summary>
/// Piper TTS chạy offline (không giới hạn). Hỗ trợ cả bản binary (rhasspy/piper) và bản pip (piper-tts):
/// cả hai đều nhận --model / --config / --output_file / --length_scale / --speaker và đọc văn bản từ stdin.
/// </summary>
public sealed class PiperEngine(string exe, string model, int? speaker, double lengthScale) : ITtsEngine
{
    private readonly SemaphoreSlim _configLock = new(1, 1);
    private string? _configOverride; // file .json đã lọc, dùng cho piper.exe bản cũ

    public string Extension => ".wav";
    public string CacheId => $"piper|{Path.GetFileName(model)}|{new FileInfo(model).Length}|{speaker}|{lengthScale:0.###}";
    public int DefaultConcurrency => Math.Max(1, Environment.ProcessorCount / 2);

    public async Task SynthesizeAsync(string text, double speed, string outPath, CancellationToken ct)
    {
        try
        {
            await RunPiperAsync(text, speed, outPath, _configOverride, ct);
        }
        catch (InvalidOperationException ex) when (_configOverride is null && IsMultiCodepointError(ex.Message))
        {
            // piper.exe bản 2023 (rhasspy/piper) không đọc được file .onnx.json định dạng mới
            // (khóa nhiều ký tự như "aɪ" trong phoneme_id_map). Tạo bản .json đã lọc rồi chạy lại.
            var cfg = await EnsureLegacyConfigAsync(ct);
            await RunPiperAsync(text, speed, outPath, cfg, ct);
        }
    }

    private async Task RunPiperAsync(string text, double speed, string outPath, string? config, CancellationToken ct)
    {
        var ls = lengthScale / Math.Max(speed, 0.1);
        var args = new List<string> { "--model", model };
        if (config is not null) { args.Add("--config"); args.Add(config); }
        args.AddRange(["--output_file", outPath, "--length_scale", ls.ToString("0.###", CultureInfo.InvariantCulture)]);
        if (speaker is not null) { args.Add("--speaker"); args.Add(speaker.Value.ToString(CultureInfo.InvariantCulture)); }

        // Piper coi mỗi dòng là một câu: gộp thành một dòng.
        var line = text.Replace('\n', ' ').Replace('\r', ' ') + "\n";
        await ProcessRunner.RunCheckedAsync(exe, args, line, ct);
        if (!File.Exists(outPath) || new FileInfo(outPath).Length < 100)
            throw new InvalidOperationException("Piper không tạo ra file audio.");
    }

    private static bool IsMultiCodepointError(string message) =>
        message.Contains("not a single codepoint", StringComparison.OrdinalIgnoreCase);

    private async Task<string> EnsureLegacyConfigAsync(CancellationToken ct)
    {
        await _configLock.WaitAsync(ct);
        try
        {
            if (_configOverride is not null) return _configOverride;

            var src = model + ".json";
            if (!File.Exists(src))
                throw new InvalidOperationException($"Không tìm thấy file cấu hình model: {src}");

            var root = JsonNode.Parse(await File.ReadAllTextAsync(src, ct))!.AsObject();
            if (root["phoneme_id_map"] is JsonObject map)
            {
                foreach (var key in map.Select(kv => kv.Key).Where(k => k.EnumerateRunes().Count() > 1).ToList())
                    map.Remove(key);
            }
            root.Remove("vowel_clusters");

            var dir = Path.Combine(Path.GetTempPath(), "subdub-piper");
            Directory.CreateDirectory(dir);
            var dst = Path.Combine(dir, Path.GetFileName(src).Replace(".onnx.json", ".legacy.onnx.json"));
            await File.WriteAllTextAsync(dst, root.ToJsonString(new System.Text.Json.JsonSerializerOptions
                { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), ct);
            _configOverride = dst;
            return dst;
        }
        finally
        {
            _configLock.Release();
        }
    }
}
