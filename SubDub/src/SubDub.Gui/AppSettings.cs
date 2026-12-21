using System.Text.Json;

namespace SubDub.Gui;

/// <summary>Cài đặt lưu ở %AppData%\SubDub\settings.json.</summary>
public sealed class AppSettings
{
    public string Engine { get; set; } = "Edge";
    public string Voice { get; set; } = "vi-VN-HoaiMyNeural";
    public int Rate { get; set; }
    public int Pitch { get; set; }
    public string EdgeVersion { get; set; } = new Options().EdgeVersion;
    public string EdgeCli { get; set; } = "edge-tts";
    public string PiperExe { get; set; } = "piper";
    public string PiperModel { get; set; } = "";
    public int PiperSpeaker { get; set; } = -1;
    public double PiperLengthScale { get; set; } = 1.0;

    public double MaxSpeed { get; set; } = 1.5;
    public int DuckPercent { get; set; } = 25;
    public bool ReplaceAudio { get; set; }
    public bool KeepOriginalTrack { get; set; }
    public double VoiceGain { get; set; } = 1.0;
    public string Bitrate { get; set; } = "192k";

    public int Concurrency { get; set; }
    public string CacheDir { get; set; } = new Options().CacheDir;
    public string Ffmpeg { get; set; } = "ffmpeg";
    public string PreviewText { get; set; } = "Xin chào, đây là giọng đọc thử cho bộ phim của bạn.";
    public string LastFolder { get; set; } = "";

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SubDub", "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
        }
        catch { /* file hỏng: dùng mặc định */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch { /* không quan trọng */ }
    }
}
