using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SubDub;

public sealed record Cue(int Index, TimeSpan Start, TimeSpan End, string Text);

/// <summary>Đọc file .srt (và .vtt cơ bản), làm sạch tag định dạng.</summary>
public static partial class Srt
{
    [GeneratedRegex(@"^\s*(?<s>[\d:.,]+)\s*-->\s*(?<e>[\d:.,]+)")]
    private static partial Regex TimeLine();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex AssTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static List<Cue> Load(string path)
    {
        var raw = File.ReadAllText(path, DetectEncoding(path));
        return Parse(raw);
    }

    public static List<Cue> Parse(string content)
    {
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var cues = new List<Cue>();
        int i = 0;
        while (i < lines.Length)
        {
            var m = TimeLine().Match(lines[i]);
            if (!m.Success) { i++; continue; }

            var start = ParseTime(m.Groups["s"].Value);
            var end = ParseTime(m.Groups["e"].Value);
            i++;
            var sb = new StringBuilder();
            while (i < lines.Length && lines[i].Trim().Length > 0)
            {
                // Một số file thiếu dòng trống giữa các cue: dừng nếu gặp số thứ tự + dòng thời gian.
                if (i + 1 < lines.Length && int.TryParse(lines[i].Trim(), out _) && TimeLine().IsMatch(lines[i + 1])) break;
                if (TimeLine().IsMatch(lines[i])) break;
                sb.Append(lines[i]).Append(' ');
                i++;
            }

            var text = Clean(sb.ToString());
            if (end < start) end = start;
            cues.Add(new Cue(cues.Count + 1, start, end, text));
        }

        cues.Sort((a, b) => a.Start.CompareTo(b.Start));
        return cues;
    }

    public static string Clean(string s)
    {
        s = HtmlTag().Replace(s, " ");
        s = AssTag().Replace(s, " ");
        s = s.Replace("\\N", " ").Replace("\\n", " ").Replace("♪", " ").Replace("♫", " ");
        s = Spaces().Replace(s, " ").Trim();
        // Bỏ cue chỉ toàn ký hiệu (vd "...", "-", "[ ]").
        return s.Any(char.IsLetterOrDigit) ? s : "";
    }

    private static TimeSpan ParseTime(string t)
    {
        t = t.Replace(',', '.');
        var parts = t.Split(':');
        double h = 0, m, sec;
        if (parts.Length == 3)
        {
            h = double.Parse(parts[0], CultureInfo.InvariantCulture);
            m = double.Parse(parts[1], CultureInfo.InvariantCulture);
            sec = double.Parse(parts[2], CultureInfo.InvariantCulture);
        }
        else if (parts.Length == 2)
        {
            m = double.Parse(parts[0], CultureInfo.InvariantCulture);
            sec = double.Parse(parts[1], CultureInfo.InvariantCulture);
        }
        else throw new FormatException($"Mốc thời gian không hợp lệ: {t}");
        return TimeSpan.FromSeconds(h * 3600 + m * 60 + sec);
    }

    private static Encoding DetectEncoding(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode;
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode;
        // Mặc định UTF-8 (File.ReadAllText tự bỏ BOM). Nếu không phải UTF-8 hợp lệ thì thử Windows-1258.
        try
        {
            new UTF8Encoding(false, true).GetString(bytes);
            return new UTF8Encoding(false);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1258);
        }
    }
}
