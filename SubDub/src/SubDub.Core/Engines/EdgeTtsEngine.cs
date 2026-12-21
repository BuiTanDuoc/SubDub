using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SubDub.Engines;

public sealed record EdgeVoice(string Name, string Locale, string Gender);

/// <summary>
/// Client Edge "Read Aloud" TTS viết bằng C# (cùng giao thức với thư viện Python edge-tts).
/// Đây là dịch vụ không chính thức: miễn phí, không cần key, nhưng có thể đổi cơ chế bất kỳ lúc nào.
/// Khi bị 403 liên tục: thử --edge-version mới hơn, hoặc chuyển sang --engine edge-cli (pip install -U edge-tts).
/// </summary>
public sealed partial class EdgeTtsEngine : ITtsEngine
{
    private const string TrustedClientToken = "6A5AA1D4EAFF4E9FB37E23D68491D6F4";
    private const string WssUrl = "wss://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1";
    private const string VoicesUrl = "https://speech.platform.bing.com/consumer/speech/synthesize/readaloud/voices/list";

    private static double _clockSkewSeconds;
    private readonly string _voiceFullName;
    private readonly string _voice;
    private readonly string _pitch;
    private readonly double _baseRate; // 0.10 = +10%
    private readonly string _secMsGecVersion;
    private readonly string _chromiumMajor;

    public EdgeTtsEngine(string voice, string rate, string pitch, string secMsGecVersion)
    {
        _voice = voice;
        _voiceFullName = ToFullVoiceName(voice);
        if (!PitchRegex().IsMatch(pitch)) throw new ArgumentException($"--pitch không hợp lệ: {pitch} (vd +0Hz, -5Hz)");
        _pitch = pitch;
        _baseRate = ParsePercent(rate);
        _secMsGecVersion = secMsGecVersion;
        var m = Regex.Match(secMsGecVersion, @"\d-(\d+)\.");
        _chromiumMajor = m.Success ? m.Groups[1].Value : "143";
    }

    public string Extension => ".mp3";
    public string CacheId => $"edge|{_voice}|{_pitch}|{_baseRate:0.###}";
    public int DefaultConcurrency => 3;

    // ---- Điều tiết dùng chung cho mọi luồng ----
    // Edge cắt kết nối ("closed the WebSocket connection without completing the close handshake")
    // khi một IP mở quá nhiều kết nối liên tiếp. Mọi luồng xếp hàng qua một cổng chung:
    // các lần kết nối cách nhau tối thiểu MinSpacing; mỗi lần lỗi thì giãn thêm (penalty) và
    // tạm dừng cả nhóm vài giây; mỗi lần thành công thì giảm dần penalty.
    private static readonly SemaphoreSlim ConnectGate = new(1, 1);
    private static readonly Lock ThrottleLock = new();
    private static DateTime _nextConnectAt = DateTime.MinValue;
    private static double _penaltySeconds;
    private const double MinSpacingSeconds = 0.3;
    private const int MaxAttempts = 6;

    private static async Task WaitTurnAsync(CancellationToken ct)
    {
        await ConnectGate.WaitAsync(ct);
        try
        {
            TimeSpan wait;
            lock (ThrottleLock) wait = _nextConnectAt - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            lock (ThrottleLock) _nextConnectAt = DateTime.UtcNow.AddSeconds(MinSpacingSeconds + _penaltySeconds);
        }
        finally
        {
            ConnectGate.Release();
        }
    }

    private static void ReportSuccess()
    {
        lock (ThrottleLock) _penaltySeconds = Math.Max(0, _penaltySeconds * 0.8 - 0.05);
    }

    private static void ReportFailure()
    {
        lock (ThrottleLock)
        {
            _penaltySeconds = Math.Clamp(_penaltySeconds * 2, 0.5, 4);
            var pauseUntil = DateTime.UtcNow.AddSeconds(3 + _penaltySeconds);
            if (pauseUntil > _nextConnectAt) _nextConnectAt = pauseUntil;
        }
    }

    public async Task SynthesizeAsync(string text, double speed, string outPath, CancellationToken ct)
    {
        var ratePercent = (int)Math.Round(((1 + _baseRate) * speed - 1) * 100);
        ratePercent = Math.Clamp(ratePercent, -50, 100);
        var rate = (ratePercent >= 0 ? "+" : "") + ratePercent.ToString(CultureInfo.InvariantCulture) + "%";

        Exception? last = null;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            await WaitTurnAsync(ct);
            try
            {
                var audio = await SynthesizeOnceAsync(text, rate, ct);
                await File.WriteAllBytesAsync(outPath, audio, ct);
                ReportSuccess();
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                last = ex;
                ReportFailure();
                if (attempt == MaxAttempts) break;
                // Lùi theo cấp số nhân + ngẫu nhiên để các luồng không thử lại cùng lúc: ~2, 4, 8, 16, 30 giây.
                var delay = Math.Min(Math.Pow(2, attempt), 30) + Random.Shared.NextDouble() * 1.5;
                await Task.Delay(TimeSpan.FromSeconds(delay), ct);
            }
        }
        throw new InvalidOperationException($"Edge TTS thất bại sau {MaxAttempts} lần thử: {last?.Message}", last);
    }

    private async Task<byte[]> SynthesizeOnceAsync(string text, string rate, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        ConfigureHeaders(ws.Options);
        ws.Options.CollectHttpResponseDetails = true;
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

        var connectionId = Guid.NewGuid().ToString("N");
        var url = $"{WssUrl}?TrustedClientToken={TrustedClientToken}&ConnectionId={connectionId}" +
                  $"&Sec-MS-GEC={GenerateSecMsGec()}&Sec-MS-GEC-Version={_secMsGecVersion}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var token = timeout.Token;

        try
        {
            await ws.ConnectAsync(new Uri(url), token);
        }
        catch (WebSocketException) when (ws.HttpStatusCode == HttpStatusCode.Forbidden)
        {
            AdjustClockSkew(ws.HttpResponseHeaders);
            throw new InvalidOperationException("Edge từ chối kết nối (403). Đã chỉnh lệch giờ, sẽ thử lại.");
        }

        var date = JsDate();
        var config = $"X-Timestamp:{date}\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n" +
                     "{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\"," +
                     "\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}\r\n";
        await SendTextAsync(ws, config, token);

        var ssml = "<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'>" +
                   $"<voice name='{_voiceFullName}'><prosody pitch='{_pitch}' rate='{rate}' volume='+0%'>" +
                   $"{EscapeText(text)}</prosody></voice></speak>";
        var ssmlMsg = $"X-RequestId:{Guid.NewGuid():N}\r\nContent-Type:application/ssml+xml\r\n" +
                      $"X-Timestamp:{date}Z\r\nPath:ssml\r\n\r\n{ssml}";
        await SendTextAsync(ws, ssmlMsg, token);

        using var audio = new MemoryStream();
        using var msg = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            msg.SetLength(0);
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buffer, token);
                if (r.MessageType == WebSocketMessageType.Close)
                    throw new InvalidOperationException($"Edge đóng kết nối: {ws.CloseStatus} {ws.CloseStatusDescription}");
                msg.Write(buffer, 0, r.Count);
            } while (!r.EndOfMessage);

            if (r.MessageType == WebSocketMessageType.Text)
            {
                var s = Encoding.UTF8.GetString(msg.GetBuffer(), 0, (int)msg.Length);
                if (s.Contains("Path:turn.end", StringComparison.Ordinal)) break;
            }
            else
            {
                var data = msg.GetBuffer();
                var len = (int)msg.Length;
                if (len < 2) continue;
                var headerLen = (data[0] << 8) | data[1];
                if (2 + headerLen > len) continue;
                var header = Encoding.ASCII.GetString(data, 2, headerLen);
                if (header.Contains("Path:audio\r\n", StringComparison.Ordinal) || header.EndsWith("Path:audio", StringComparison.Ordinal))
                    audio.Write(data, 2 + headerLen, len - 2 - headerLen);
            }
        }

        try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch { /* ignore */ }
        if (audio.Length == 0) throw new InvalidOperationException("Edge không trả về audio (kiểm tra tên giọng).");
        return audio.ToArray();
    }

    private void ConfigureHeaders(ClientWebSocketOptions o)
    {
        o.SetRequestHeader("Pragma", "no-cache");
        o.SetRequestHeader("Cache-Control", "no-cache");
        o.SetRequestHeader("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold");
        o.SetRequestHeader("User-Agent", UserAgent(_chromiumMajor));
        o.SetRequestHeader("Accept-Language", "en-US,en;q=0.9");
        o.SetRequestHeader("Cookie", $"muid={RandomNumberGenerator.GetHexString(32)};");
    }

    private static string UserAgent(string major) =>
        $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36 Edg/{major}.0.0.0";

    private static Task SendTextAsync(ClientWebSocket ws, string s, CancellationToken ct) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, ct);

    /// <summary>Token Sec-MS-GEC v2 (xem EdgeToken), đã bù lệch giờ với máy chủ.</summary>
    public static string GenerateSecMsGec(double? unixTimestamp = null) =>
        EdgeToken.Generate(TrustedClientToken,
            unixTimestamp ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 + _clockSkewSeconds);

    private static void AdjustClockSkew(IReadOnlyDictionary<string, IEnumerable<string>>? headers)
    {
        if (headers is null) return;
        var dateHeader = headers.FirstOrDefault(h => h.Key.Equals("Date", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
        if (dateHeader is not null && DateTimeOffset.TryParse(dateHeader, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var server))
        {
            _clockSkewSeconds += (server - DateTimeOffset.UtcNow).TotalSeconds;
        }
    }

    private static string JsDate() =>
        DateTime.UtcNow.ToString("ddd MMM dd yyyy HH:mm:ss", CultureInfo.InvariantCulture) +
        " GMT+0000 (Coordinated Universal Time)";

    private static string EscapeText(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            // Bỏ ký tự điều khiển mà dịch vụ không chấp nhận.
            if (char.IsControl(c)) { sb.Append(' '); continue; }
            sb.Append(c);
        }
        return SecurityElement.Escape(sb.ToString());
    }

    private static double ParsePercent(string s)
    {
        var m = Regex.Match(s.Trim(), @"^([+-]?\d+(?:\.\d+)?)%?$");
        if (!m.Success) throw new ArgumentException($"--rate không hợp lệ: {s} (vd +10%, -5%)");
        return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0;
    }

    /// <summary>vi-VN-HoaiMyNeural → Microsoft Server Speech Text to Speech Voice (vi-VN, HoaiMyNeural)</summary>
    public static string ToFullVoiceName(string voice)
    {
        if (voice.StartsWith("Microsoft Server Speech", StringComparison.Ordinal)) return voice;
        var m = ShortVoiceRegex().Match(voice);
        if (!m.Success) throw new ArgumentException($"Tên giọng không hợp lệ: {voice} (vd vi-VN-HoaiMyNeural)");
        var lang = m.Groups["lang"].Value;
        var region = m.Groups["region"].Value;
        var name = m.Groups["name"].Value;
        if (name.Contains('-'))
        {
            var idx = name.IndexOf('-');
            region = $"{region}-{name[..idx]}";
            name = name[(idx + 1)..];
        }
        return $"Microsoft Server Speech Text to Speech Voice ({lang}-{region}, {name})";
    }

    public static async Task<List<EdgeVoice>> ListVoicesAsync(string? filter, string secMsGecVersion, CancellationToken ct)
    {
        var major = Regex.Match(secMsGecVersion, @"\d-(\d+)\.") is { Success: true } mm ? mm.Groups[1].Value : "143";
        using var http = new HttpClient();
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent(major));
        http.DefaultRequestHeaders.TryAddWithoutValidation("Authority", "speech.platform.bing.com");
        http.DefaultRequestHeaders.TryAddWithoutValidation("Sec-CH-UA-Mobile", "?0");
        var url = $"{VoicesUrl}?trustedclienttoken={TrustedClientToken}&Sec-MS-GEC={GenerateSecMsGec()}&Sec-MS-GEC-Version={secMsGecVersion}";
        var json = await http.GetStringAsync(url, ct);
        using var doc = JsonDocument.Parse(json);
        var rows = doc.RootElement.EnumerateArray()
            .Select(v => new EdgeVoice(v.GetProperty("ShortName").GetString() ?? "",
                          v.GetProperty("Locale").GetString() ?? "",
                          v.GetProperty("Gender").GetString() ?? ""))
            .Where(v => filter is null || v.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                       || v.Locale.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(v => v.Name)
            .ToList();
        return rows;
    }

    [GeneratedRegex(@"^(?<lang>[a-z]{2,})-(?<region>[A-Z]{2,})-(?<name>.+Neural)$")]
    private static partial Regex ShortVoiceRegex();

    [GeneratedRegex(@"^[+-]\d+Hz$")]
    private static partial Regex PitchRegex();
}
