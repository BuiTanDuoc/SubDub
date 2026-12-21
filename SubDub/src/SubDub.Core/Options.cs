using System.Globalization;

namespace SubDub;

public enum EngineKind { Edge, EdgeCli, Piper }

public sealed class Options
{
    public string? Srt { get; set; }
    public string? Video { get; set; }
    public string? Output { get; set; }

    public EngineKind Engine { get; set; } = EngineKind.Edge;
    public string Voice { get; set; } = "vi-VN-HoaiMyNeural";
    public string Rate { get; set; } = "+0%";
    public string Pitch { get; set; } = "+0Hz";
    public string EdgeVersion { get; set; } = "2-143.0.3650.75";
    public string EdgeCli { get; set; } = "edge-tts";

    public string PiperExe { get; set; } = "piper";
    public string? PiperModel { get; set; }
    public int? PiperSpeaker { get; set; }
    public double PiperLengthScale { get; set; } = 1.0;

    public double MaxSpeed { get; set; } = 1.5;
    public double Duck { get; set; } = 0.25;
    public bool ReplaceAudio { get; set; }
    public bool KeepOriginalTrack { get; set; }
    public double VoiceGain { get; set; } = 1.0;
    public string AudioBitrate { get; set; } = "192k";

    public int Concurrency { get; set; } = 0; // 0 = tự chọn theo engine
    public string CacheDir { get; set; } = Path.Combine(Path.GetTempPath(), "subdub-cache");
    public string Ffmpeg { get; set; } = "ffmpeg";
    public string Ffprobe { get; set; } = "ffprobe";

    public bool ListVoices { get; set; }
    public string? ListVoicesFilter { get; set; }
    public bool Help { get; set; }

    public bool AudioOnly => Output is not null &&
        Path.GetExtension(Output).ToLowerInvariant() is ".mp3" or ".wav" or ".m4a" or ".aac" or ".ogg" or ".flac";

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string Next()
            {
                if (i + 1 >= args.Length) throw new ArgumentException($"Thiếu giá trị cho {a}");
                return args[++i];
            }
            double NextDouble() => double.Parse(Next(), CultureInfo.InvariantCulture);

            switch (a)
            {
                case "-h": case "--help": o.Help = true; break;
                case "-s": case "--srt": o.Srt = Next(); break;
                case "-v": case "--video": o.Video = Next(); break;
                case "-o": case "--out": o.Output = Next(); break;
                case "-e": case "--engine":
                    o.Engine = Next().ToLowerInvariant() switch
                    {
                        "edge" => EngineKind.Edge,
                        "edge-cli" => EngineKind.EdgeCli,
                        "piper" => EngineKind.Piper,
                        var x => throw new ArgumentException($"Engine không hỗ trợ: {x} (edge | edge-cli | piper)")
                    };
                    break;
                case "--voice": o.Voice = Next(); break;
                case "--rate": o.Rate = Next(); break;
                case "--pitch": o.Pitch = Next(); break;
                case "--edge-version": o.EdgeVersion = Next(); break;
                case "--edge-cli": o.EdgeCli = Next(); break;
                case "--piper": o.PiperExe = Next(); break;
                case "-m": case "--model": o.PiperModel = Next(); break;
                case "--speaker": o.PiperSpeaker = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--length-scale": o.PiperLengthScale = NextDouble(); break;
                case "--max-speed": o.MaxSpeed = NextDouble(); break;
                case "--duck": o.Duck = NextDouble(); break;
                case "--replace-audio": o.ReplaceAudio = true; break;
                case "--keep-original-track": o.KeepOriginalTrack = true; break;
                case "--voice-gain": o.VoiceGain = NextDouble(); break;
                case "--bitrate": o.AudioBitrate = Next(); break;
                case "-j": case "--concurrency": o.Concurrency = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                case "--cache": o.CacheDir = Next(); break;
                case "--ffmpeg": o.Ffmpeg = Next(); break;
                case "--ffprobe": o.Ffprobe = Next(); break;
                case "--list-voices":
                    o.ListVoices = true;
                    if (i + 1 < args.Length && !args[i + 1].StartsWith('-')) o.ListVoicesFilter = args[++i];
                    break;
                default: throw new ArgumentException($"Tham số không rõ: {a}");
            }
        }
        return o;
    }

    public void Validate()
    {
        if (Srt is null) throw new ArgumentException("Cần --srt <file>");
        if (!File.Exists(Srt)) throw new ArgumentException($"Không tìm thấy file phụ đề: {Srt}");
        if (Output is null) throw new ArgumentException("Cần --out <file>");
        if (Video is not null && !File.Exists(Video)) throw new ArgumentException($"Không tìm thấy video: {Video}");
        if (Video is null && !AudioOnly)
            throw new ArgumentException("Không có --video thì --out phải là file âm thanh (.mp3, .wav, .m4a...)");
        if (Engine == EngineKind.Piper && (PiperModel is null || !File.Exists(PiperModel)))
            throw new ArgumentException("Engine piper cần --model <đường dẫn file .onnx> (kèm file .onnx.json cùng thư mục)");
        if (MaxSpeed < 1 || MaxSpeed > 3) throw new ArgumentException("--max-speed nên trong khoảng 1.0 - 3.0");
        if (Duck < 0 || Duck > 1) throw new ArgumentException("--duck phải trong khoảng 0.0 - 1.0");
    }

    public const string HelpText = """
        SubDub - tạo thuyết minh từ phụ đề (.srt) bằng Edge TTS hoặc Piper

        Cách dùng:
          subdub --srt phim.srt --out thuyetminh.mp3 [tùy chọn]
          subdub --srt phim.srt --video phim.mp4 --out phim-tm.mp4 [tùy chọn]
          subdub --list-voices [vi-VN]

        Đầu vào / đầu ra:
          -s, --srt <file>            File phụ đề .srt (hoặc .vtt)
          -v, --video <file>          Video gốc (tùy chọn)
          -o, --out <file>            .mp3/.wav/.m4a = chỉ xuất giọng đọc; .mp4/.mkv = video thuyết minh

        Engine:
          -e, --engine <tên>          edge (mặc định) | edge-cli | piper
              --voice <tên>           Giọng Edge (mặc định vi-VN-HoaiMyNeural; nam: vi-VN-NamMinhNeural)
              --rate <+N%>            Tốc độ gốc của Edge, vd +10%
              --pitch <+NHz>          Cao độ Edge, vd -2Hz
              --edge-version <v>      Giá trị Sec-MS-GEC-Version (đổi khi Microsoft cập nhật)
              --edge-cli <lệnh>       Lệnh edge-tts (Python) cho engine edge-cli
              --piper <exe>           Đường dẫn piper (mặc định "piper")
          -m, --model <file.onnx>     Model giọng Piper
              --speaker <id>          Speaker id (model nhiều giọng)
              --length-scale <x>      Độ dài âm gốc của Piper (1.0; >1 chậm hơn)

        Khớp thời gian & trộn:
              --max-speed <x>         Tăng tốc tối đa khi câu đọc dài hơn phụ đề (mặc định 1.5)
              --duck <0..1>           Âm lượng tiếng gốc khi đang thuyết minh (mặc định 0.25)
              --replace-audio         Bỏ hẳn tiếng gốc, chỉ giữ thuyết minh
              --keep-original-track   Giữ tiếng gốc thành track âm thanh thứ 2 (nên dùng .mkv)
              --voice-gain <x>        Hệ số âm lượng giọng đọc (mặc định 1.0)
              --bitrate <b>           Bitrate âm thanh đầu ra (mặc định 192k)

        Khác:
          -j, --concurrency <n>       Số câu xử lý song song (edge: 4, piper: số nhân CPU)
              --cache <thư mục>       Thư mục cache audio (chạy lại không phải tổng hợp lại)
              --ffmpeg / --ffprobe    Đường dẫn ffmpeg / ffprobe
          -h, --help
        """;
}
