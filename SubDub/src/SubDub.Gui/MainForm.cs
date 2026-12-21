using System.Diagnostics;
using System.Media;
using Sunny.UI;
using SubDub.Engines;

namespace SubDub.Gui;

public sealed class MainForm : UIForm
{
    private static readonly string[] VideoExts = [".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".ts", ".wmv", ".flv"];
    private static readonly string[] SubExts = [".srt", ".vtt"];

    private readonly AppSettings _settings = AppSettings.Load();
    private CancellationTokenSource? _cts;
    private SoundPlayer? _player;
    private string? _lastOutput;

    // Tệp
    private UITextBox txtSrt = null!, txtVideo = null!, txtOut = null!;
    private UILabel lblMode = null!;
    // Engine
    private UIRadioButton rbEdge = null!, rbEdgeCli = null!, rbPiper = null!;
    private Panel pnlEdge = null!, pnlPiper = null!;
    private UIComboBox cboVoice = null!;
    private UISymbolButton btnLoadVoices = null!, btnPreview = null!;
    private UIIntegerUpDown numRate = null!, numPitch = null!, numSpeaker = null!;
    private UITextBox txtPiperExe = null!, txtModel = null!, txtPreview = null!;
    private UIDoubleUpDown numLengthScale = null!;
    // Trộn
    private UIDoubleUpDown numMaxSpeed = null!, numVoiceGain = null!;
    private UITrackBar trkDuck = null!;
    private UILabel lblDuck = null!;
    private UICheckBox chkReplace = null!, chkKeepTrack = null!;
    private UIComboBox cboBitrate = null!;
    // Nâng cao
    private UIIntegerUpDown numConcurrency = null!;
    private UITextBox txtCache = null!, txtFfmpeg = null!, txtEdgeVersion = null!, txtEdgeCli = null!;
    // Hành động
    private UISymbolButton btnStart = null!, btnStop = null!, btnOpen = null!;
    private UIProcessBar progress = null!;
    private UILabel lblStatus = null!;
    private UIRichTextBox txtLog = null!;
    private readonly List<Control> _inputs = [];

    public MainForm()
    {
        Text = "SubDub - Tạo thuyết minh phim từ phụ đề";
        AutoScaleMode = AutoScaleMode.None; // SunnyUI tự co giãn theo DPI (UIStyles.DPIScale)
        ClientSize = new Size(1120, 840);
        MinimumSize = new Size(1136, 700);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        BuildLayout();
        LoadSettings();
        UpdateEngineVisibility();
        UpdateMode();

        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += OnDragDrop;
        FormClosing += OnFormClosing;
        Log("Kéo thả file .srt và video vào cửa sổ, hoặc bấm nút thư mục để chọn.");
    }

    // ================= Bố cục =================

    private void BuildLayout()
    {
        // ----- Tệp -----
        var gFiles = Group("Tệp", 10, 45, 545, 175);
        txtSrt = FileRow(gFiles, "Phụ đề", 35, "File .srt hoặc .vtt", () => PickSrt());
        txtVideo = FileRow(gFiles, "Video gốc", 75, "Tùy chọn - để trống nếu chỉ xuất MP3", () => PickVideo(), clearable: true);
        txtOut = FileRow(gFiles, "Xuất ra", 115, ".mp3 / .wav / .mp4 / .mkv", () => PickOutput());
        lblMode = Label(gFiles, "", 120, 145, 410);
        lblMode.ForeColor = Color.SeaGreen;
        txtVideo.TextChanged += (_, _) => UpdateMode();
        txtOut.TextChanged += (_, _) => UpdateMode();

        // ----- Engine -----
        var gEngine = Group("Engine đọc", 10, 230, 545, 295);
        rbEdge = Radio(gEngine, "Edge TTS", 15, 35, 120);
        rbEdgeCli = Radio(gEngine, "Edge (lệnh edge-tts)", 140, 35, 190);
        rbPiper = Radio(gEngine, "Piper (offline)", 335, 35, 180);
        foreach (var rb in new[] { rbEdge, rbEdgeCli, rbPiper }) rb.CheckedChanged += (_, _) => UpdateEngineVisibility();

        pnlEdge = SubPanel(gEngine, 75);
        Label(pnlEdge, "Giọng", 5, 0);
        cboVoice = new UIComboBox { Location = new Point(110, 0), Size = new Size(295, 29), DropDownStyle = UIDropDownStyle.DropDown };
        cboVoice.Items.AddRange(["vi-VN-HoaiMyNeural", "vi-VN-NamMinhNeural"]);
        pnlEdge.Controls.Add(cboVoice);
        btnLoadVoices = Button(pnlEdge, "Tải DS", 61473, 410, 0, 110);
        btnLoadVoices.Click += async (_, _) => await LoadVoicesAsync();
        Label(pnlEdge, "Tốc độ (%)", 5, 42);
        numRate = IntUpDown(pnlEdge, 110, 42, -50, 100);
        Label(pnlEdge, "Cao độ (Hz)", 275, 42, 95);
        numPitch = IntUpDown(pnlEdge, 370, 42, -50, 50);

        pnlPiper = SubPanel(gEngine, 75);
        txtPiperExe = FileRow(pnlPiper, "Piper", 0, "piper (trong PATH) hoặc đường dẫn piper.exe", () => PickFile(txtPiperExe, "piper|piper.exe;piper|Tất cả|*.*"), x: 5);
        txtModel = FileRow(pnlPiper, "Model", 40, "vi_VN-vais1000-medium.onnx", () => PickFile(txtModel, "Model Piper|*.onnx"), x: 5);
        Label(pnlPiper, "Speaker", 5, 80);
        numSpeaker = IntUpDown(pnlPiper, 110, 80, -1, 999);
        Label(pnlPiper, "Length scale", 275, 80, 95);
        numLengthScale = DoubleUpDown(pnlPiper, 370, 80, 0.5, 2.0, 0.05);

        Label(gEngine, "Nghe thử", 15, 205);
        txtPreview = TextBox(gEngine, 120, 205, 300, "Câu đọc thử");
        btnPreview = Button(gEngine, "Nghe", 61515, 425, 205, 105);
        btnPreview.Click += async (_, _) => await PreviewAsync();
        var hint = Label(gEngine, "Edge: tự nhiên, cần mạng, có thể bị giới hạn.  Piper: offline, không giới hạn.", 15, 250, 515);
        hint.ForeColor = Color.Gray;

        // ----- Khớp thời gian & trộn -----
        var gMix = Group("Khớp thời gian & trộn âm", 565, 45, 545, 260);
        Label(gMix, "Tăng tốc tối đa", 15, 35, 130);
        numMaxSpeed = DoubleUpDown(gMix, 150, 35, 1.0, 3.0, 0.05);
        Label(gMix, "lần, khi câu dài hơn phụ đề", 310, 35, 225).ForeColor = Color.Gray;

        Label(gMix, "Tiếng gốc khi đọc", 15, 75, 130);
        trkDuck = new UITrackBar { Location = new Point(150, 75), Size = new Size(300, 29), Minimum = 0, Maximum = 100 };
        gMix.Controls.Add(trkDuck);
        lblDuck = Label(gMix, "25%", 460, 75, 70);
        trkDuck.ValueChanged += (_, _) => lblDuck.Text = $"{trkDuck.Value}%";

        chkReplace = Check(gMix, "Bỏ hẳn tiếng gốc", 15, 115, 240);
        chkKeepTrack = Check(gMix, "Giữ tiếng gốc làm track 2", 265, 115, 265);
        chkReplace.CheckedChanged += (_, _) => trkDuck.Enabled = !chkReplace.Checked;

        Label(gMix, "Âm lượng giọng", 15, 155, 130);
        numVoiceGain = DoubleUpDown(gMix, 150, 155, 0.1, 4.0, 0.1);
        Label(gMix, "Bitrate", 15, 195, 130);
        cboBitrate = new UIComboBox { Location = new Point(150, 195), Size = new Size(150, 29), DropDownStyle = UIDropDownStyle.DropDownList };
        cboBitrate.Items.AddRange(["128k", "160k", "192k", "256k", "320k"]);
        gMix.Controls.Add(cboBitrate);

        // ----- Nâng cao -----
        var gAdv = Group("Nâng cao", 565, 315, 545, 210);
        Label(gAdv, "Song song", 15, 35, 130);
        numConcurrency = IntUpDown(gAdv, 150, 35, 0, 32);
        Label(gAdv, "câu (0 = tự động)", 310, 35, 200).ForeColor = Color.Gray;
        txtCache = FileRow(gAdv, "Thư mục cache", 75, "", () => PickFolder(txtCache), labelW: 130, x: 15);
        txtFfmpeg = FileRow(gAdv, "ffmpeg", 115, "ffmpeg (trong PATH) hoặc đường dẫn ffmpeg.exe", () => PickFile(txtFfmpeg, "ffmpeg|ffmpeg.exe;ffmpeg|Tất cả|*.*"), labelW: 130, x: 15);
        Label(gAdv, "Edge version", 15, 155, 130);
        txtEdgeVersion = TextBox(gAdv, 150, 155, 150, "2-143.0.3650.75");
        Label(gAdv, "edge-tts", 310, 155, 75);
        txtEdgeCli = TextBox(gAdv, 385, 155, 145, "edge-tts");

        // ----- Thanh hành động -----
        btnStart = Button(this, "Bắt đầu", 61515, 10, 540, 140);
        btnStart.Click += async (_, _) => await StartAsync();
        btnStop = Button(this, "Dừng", 61517, 160, 540, 110);
        btnStop.Enabled = false;
        btnStop.Click += (_, _) => { _cts?.Cancel(); lblStatus.Text = "Đang dừng..."; };
        btnOpen = Button(this, "Mở thư mục", 61564, 280, 540, 150);
        btnOpen.Enabled = false;
        btnOpen.Click += (_, _) => OpenOutputFolder();

        progress = new UIProcessBar { Location = new Point(445, 540), Size = new Size(665, 35), Maximum = 100, Value = 0 };
        Controls.Add(progress);
        lblStatus = new UILabel { Location = new Point(10, 582), Size = new Size(1100, 25), Text = "Sẵn sàng", TextAlign = ContentAlignment.MiddleLeft };
        Controls.Add(lblStatus);

        txtLog = new UIRichTextBox
        {
            Location = new Point(10, 612),
            Size = new Size(1100, 218),
            ReadOnly = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        Controls.Add(txtLog);
        progress.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
    }

    private UIGroupBox Group(string text, int x, int y, int w, int h)
    {
        var g = new UIGroupBox { Text = text, Location = new Point(x, y), Size = new Size(w, h), Padding = new Padding(0, 32, 0, 0) };
        Controls.Add(g);
        return g;
    }

    private Panel SubPanel(Control parent, int y)
    {
        var p = new Panel { Location = new Point(10, y), Size = new Size(525, 120), BackColor = Color.Transparent };
        parent.Controls.Add(p);
        return p;
    }

    private static UILabel Label(Control parent, string text, int x, int y, int w = 105)
    {
        var l = new UILabel { Text = text, Location = new Point(x, y), Size = new Size(w, 29), TextAlign = ContentAlignment.MiddleLeft };
        parent.Controls.Add(l);
        return l;
    }

    private UITextBox TextBox(Control parent, int x, int y, int w, string watermark)
    {
        var t = new UITextBox { Location = new Point(x, y), Size = new Size(w, 29), Watermark = watermark };
        parent.Controls.Add(t);
        _inputs.Add(t);
        return t;
    }

    private UISymbolButton Button(Control parent, string text, int symbol, int x, int y, int w)
    {
        var b = new UISymbolButton { Text = text, Symbol = symbol, Location = new Point(x, y), Size = new Size(w, parent == this ? 35 : 29) };
        parent.Controls.Add(b);
        return b;
    }

    private UITextBox FileRow(Control parent, string label, int y, string watermark, Action pick,
        bool clearable = false, int labelW = 105, int x = 15)
    {
        Label(parent, label, x, y, labelW);
        int tx = x + labelW;
        int btnW = 45;
        int right = parent.Width - 15 - (parent is Panel ? -5 : 0);
        int tw = right - tx - btnW - 5 - (clearable ? btnW + 5 : 0);
        var t = TextBox(parent, tx, y, tw, watermark);
        var b = Button(parent, "", 61564, tx + tw + 5, y, btnW);
        b.Click += (_, _) => pick();
        _inputs.Add(b);
        if (clearable)
        {
            var c = Button(parent, "", 61453, tx + tw + 10 + btnW, y, btnW); // dấu X
            c.Click += (_, _) => t.Text = "";
            _inputs.Add(c);
        }
        return t;
    }

    private UIRadioButton Radio(Control parent, string text, int x, int y, int w)
    {
        var r = new UIRadioButton { Text = text, Location = new Point(x, y), Size = new Size(w, 29), GroupIndex = 1 };
        parent.Controls.Add(r);
        _inputs.Add(r);
        return r;
    }

    private UICheckBox Check(Control parent, string text, int x, int y, int w)
    {
        var c = new UICheckBox { Text = text, Location = new Point(x, y), Size = new Size(w, 29) };
        parent.Controls.Add(c);
        _inputs.Add(c);
        return c;
    }

    private UIIntegerUpDown IntUpDown(Control parent, int x, int y, int min, int max)
    {
        var n = new UIIntegerUpDown { Location = new Point(x, y), Size = new Size(150, 29), Minimum = min, Maximum = max };
        parent.Controls.Add(n);
        _inputs.Add(n);
        return n;
    }

    private UIDoubleUpDown DoubleUpDown(Control parent, int x, int y, double min, double max, double step)
    {
        var n = new UIDoubleUpDown { Location = new Point(x, y), Size = new Size(150, 29), Minimum = min, Maximum = max, Step = step, DecimalPlaces = 2 };
        parent.Controls.Add(n);
        _inputs.Add(n);
        return n;
    }

    // ================= Cài đặt =================

    private void LoadSettings()
    {
        var s = _settings;
        (s.Engine switch { "EdgeCli" => rbEdgeCli, "Piper" => rbPiper, _ => rbEdge }).Checked = true;
        cboVoice.Text = s.Voice;
        numRate.Value = Math.Clamp(s.Rate, -50, 100);
        numPitch.Value = Math.Clamp(s.Pitch, -50, 50);
        txtEdgeVersion.Text = s.EdgeVersion;
        txtEdgeCli.Text = s.EdgeCli;
        txtPiperExe.Text = s.PiperExe;
        txtModel.Text = s.PiperModel;
        numSpeaker.Value = s.PiperSpeaker;
        numLengthScale.Value = Math.Clamp(s.PiperLengthScale, 0.5, 2.0);
        numMaxSpeed.Value = Math.Clamp(s.MaxSpeed, 1.0, 3.0);
        trkDuck.Value = Math.Clamp(s.DuckPercent, 0, 100);
        lblDuck.Text = $"{trkDuck.Value}%";
        chkReplace.Checked = s.ReplaceAudio;
        chkKeepTrack.Checked = s.KeepOriginalTrack;
        numVoiceGain.Value = Math.Clamp(s.VoiceGain, 0.1, 4.0);
        cboBitrate.SelectedIndex = Math.Max(0, cboBitrate.Items.IndexOf(s.Bitrate));
        numConcurrency.Value = Math.Clamp(s.Concurrency, 0, 32);
        txtCache.Text = s.CacheDir;
        txtFfmpeg.Text = s.Ffmpeg;
        txtPreview.Text = s.PreviewText;
    }

    private void SaveSettings()
    {
        var s = _settings;
        s.Engine = rbPiper.Checked ? "Piper" : rbEdgeCli.Checked ? "EdgeCli" : "Edge";
        s.Voice = cboVoice.Text.Trim();
        s.Rate = numRate.Value;
        s.Pitch = numPitch.Value;
        s.EdgeVersion = txtEdgeVersion.Text.Trim();
        s.EdgeCli = txtEdgeCli.Text.Trim();
        s.PiperExe = txtPiperExe.Text.Trim();
        s.PiperModel = txtModel.Text.Trim();
        s.PiperSpeaker = numSpeaker.Value;
        s.PiperLengthScale = numLengthScale.Value;
        s.MaxSpeed = numMaxSpeed.Value;
        s.DuckPercent = trkDuck.Value;
        s.ReplaceAudio = chkReplace.Checked;
        s.KeepOriginalTrack = chkKeepTrack.Checked;
        s.VoiceGain = numVoiceGain.Value;
        s.Bitrate = cboBitrate.Text;
        s.Concurrency = numConcurrency.Value;
        s.CacheDir = txtCache.Text.Trim();
        s.Ffmpeg = txtFfmpeg.Text.Trim();
        s.PreviewText = txtPreview.Text;
        s.Save();
    }

    /// <summary>Tạo Options từ giao diện. Ném ArgumentException nếu thiếu thông tin.</summary>
    private Options BuildOptions(bool engineOnly = false)
    {
        var ffmpeg = string.IsNullOrWhiteSpace(txtFfmpeg.Text) ? "ffmpeg" : txtFfmpeg.Text.Trim();
        var ffprobe = "ffprobe";
        if (Path.IsPathRooted(ffmpeg))
        {
            var dir = Path.GetDirectoryName(ffmpeg)!;
            var candidate = Path.Combine(dir, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
            if (File.Exists(candidate)) ffprobe = candidate;
        }

        var o = new Options
        {
            Engine = rbPiper.Checked ? EngineKind.Piper : rbEdgeCli.Checked ? EngineKind.EdgeCli : EngineKind.Edge,
            Voice = string.IsNullOrWhiteSpace(cboVoice.Text) ? "vi-VN-HoaiMyNeural" : cboVoice.Text.Trim(),
            Rate = (numRate.Value >= 0 ? "+" : "") + numRate.Value + "%",
            Pitch = (numPitch.Value >= 0 ? "+" : "") + numPitch.Value + "Hz",
            EdgeVersion = string.IsNullOrWhiteSpace(txtEdgeVersion.Text) ? new Options().EdgeVersion : txtEdgeVersion.Text.Trim(),
            EdgeCli = string.IsNullOrWhiteSpace(txtEdgeCli.Text) ? "edge-tts" : txtEdgeCli.Text.Trim(),
            PiperExe = string.IsNullOrWhiteSpace(txtPiperExe.Text) ? "piper" : txtPiperExe.Text.Trim(),
            PiperModel = string.IsNullOrWhiteSpace(txtModel.Text) ? null : txtModel.Text.Trim(),
            PiperSpeaker = numSpeaker.Value >= 0 ? numSpeaker.Value : null,
            PiperLengthScale = numLengthScale.Value,
            MaxSpeed = numMaxSpeed.Value,
            Duck = trkDuck.Value / 100.0,
            ReplaceAudio = chkReplace.Checked,
            KeepOriginalTrack = chkKeepTrack.Checked,
            VoiceGain = numVoiceGain.Value,
            AudioBitrate = string.IsNullOrWhiteSpace(cboBitrate.Text) ? "192k" : cboBitrate.Text,
            Concurrency = numConcurrency.Value,
            CacheDir = string.IsNullOrWhiteSpace(txtCache.Text) ? new Options().CacheDir : txtCache.Text.Trim(),
            Ffmpeg = ffmpeg,
            Ffprobe = ffprobe,
        };

        if (o.Engine == EngineKind.Piper && (o.PiperModel is null || !File.Exists(o.PiperModel)))
            throw new ArgumentException("Chưa chọn model Piper (.onnx), hoặc file không tồn tại.");
        if (engineOnly) return o;

        o.Srt = NullIfEmpty(txtSrt.Text);
        o.Video = NullIfEmpty(txtVideo.Text);
        o.Output = NullIfEmpty(txtOut.Text);
        if (o.Output is not null && o.Srt is not null &&
            Path.GetFullPath(o.Output).Equals(Path.GetFullPath(o.Video ?? o.Srt), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("File xuất ra không được trùng với file đầu vào.");
        o.Validate();
        return o;
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ================= Chọn file =================

    private void PickSrt()
    {
        using var d = new OpenFileDialog { Filter = "Phụ đề|*.srt;*.vtt|Tất cả|*.*", InitialDirectory = _settings.LastFolder };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        SetSrt(d.FileName);
    }

    private void PickVideo()
    {
        using var d = new OpenFileDialog
        {
            Filter = "Video|" + string.Join(";", VideoExts.Select(e => "*" + e)) + "|Tất cả|*.*",
            InitialDirectory = _settings.LastFolder,
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        SetVideo(d.FileName);
    }

    private void PickOutput()
    {
        using var d = new SaveFileDialog
        {
            Filter = "MP3|*.mp3|Video MP4|*.mp4|Video MKV|*.mkv|WAV|*.wav|M4A|*.m4a",
            FileName = string.IsNullOrWhiteSpace(txtOut.Text) ? "" : Path.GetFileName(txtOut.Text),
            InitialDirectory = string.IsNullOrWhiteSpace(txtOut.Text) ? _settings.LastFolder : Path.GetDirectoryName(txtOut.Text),
            FilterIndex = string.IsNullOrWhiteSpace(txtVideo.Text) ? 1 : 2,
            OverwritePrompt = true,
        };
        if (d.ShowDialog(this) == DialogResult.OK) txtOut.Text = d.FileName;
    }

    private void PickFile(UITextBox target, string filter)
    {
        using var d = new OpenFileDialog { Filter = filter };
        if (File.Exists(target.Text)) d.InitialDirectory = Path.GetDirectoryName(target.Text);
        if (d.ShowDialog(this) == DialogResult.OK) target.Text = d.FileName;
    }

    private void PickFolder(UITextBox target)
    {
        using var d = new FolderBrowserDialog { SelectedPath = target.Text, UseDescriptionForTitle = true, Description = "Chọn thư mục" };
        if (d.ShowDialog(this) == DialogResult.OK) target.Text = d.SelectedPath;
    }

    private void SetSrt(string path)
    {
        txtSrt.Text = path;
        _settings.LastFolder = Path.GetDirectoryName(path) ?? "";
        SuggestOutput();
    }

    private void SetVideo(string path)
    {
        txtVideo.Text = path;
        _settings.LastFolder = Path.GetDirectoryName(path) ?? "";
        SuggestOutput();
    }

    /// <summary>Gợi ý tên file xuất: cùng thư mục, thêm hậu tố ".thuyetminh".</summary>
    private void SuggestOutput()
    {
        var baseFile = !string.IsNullOrWhiteSpace(txtVideo.Text) ? txtVideo.Text : txtSrt.Text;
        if (string.IsNullOrWhiteSpace(baseFile)) return;
        var dir = Path.GetDirectoryName(baseFile) ?? "";
        var name = Path.GetFileNameWithoutExtension(baseFile);
        string ext = ".mp3";
        if (!string.IsNullOrWhiteSpace(txtVideo.Text))
            ext = Path.GetExtension(txtVideo.Text).ToLowerInvariant() == ".mkv" ? ".mkv" : ".mp4";
        txtOut.Text = Path.Combine(dir, $"{name}.thuyetminh{ext}");
    }

    private void UpdateMode()
    {
        var ext = Path.GetExtension(txtOut.Text).ToLowerInvariant();
        bool audio = ext is ".mp3" or ".wav" or ".m4a" or ".aac" or ".ogg" or ".flac";
        bool hasVideo = !string.IsNullOrWhiteSpace(txtVideo.Text);
        lblMode.ForeColor = Color.SeaGreen;
        if (string.IsNullOrWhiteSpace(txtOut.Text)) lblMode.Text = "";
        else if (audio) lblMode.Text = "Chế độ: chỉ xuất giọng đọc (âm thanh)";
        else if (hasVideo) lblMode.Text = "Chế độ: xuất video có thuyết minh";
        else { lblMode.Text = "Cần chọn video gốc, hoặc đổi file xuất ra .mp3"; lblMode.ForeColor = Color.IndianRed; }
    }

    private void UpdateEngineVisibility()
    {
        pnlEdge.Visible = !rbPiper.Checked;
        pnlPiper.Visible = rbPiper.Checked;
        btnLoadVoices.Enabled = rbEdge.Checked || rbEdgeCli.Checked;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (_cts is not null) return;
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return;
        foreach (var f in files)
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (SubExts.Contains(ext)) SetSrt(f);
            else if (VideoExts.Contains(ext)) SetVideo(f);
            else if (ext == ".onnx") { txtModel.Text = f; rbPiper.Checked = true; }
        }
    }

    // ================= Hành động =================

    private async Task LoadVoicesAsync()
    {
        btnLoadVoices.Enabled = false;
        try
        {
            var current = cboVoice.Text;
            var voices = await EdgeTtsEngine.ListVoicesAsync(null, BuildOptions(engineOnly: true).EdgeVersion, CancellationToken.None);
            cboVoice.Items.Clear();
            // Giọng tiếng Việt lên đầu.
            foreach (var v in voices.OrderBy(v => v.Locale.StartsWith("vi-") ? 0 : 1).ThenBy(v => v.Name))
                cboVoice.Items.Add(v.Name);
            cboVoice.Text = current;
            Log($"Đã tải {voices.Count} giọng Edge ({voices.Count(v => v.Locale.StartsWith("vi-"))} giọng tiếng Việt).");
            this.ShowSuccessTip($"Đã tải {voices.Count} giọng");
        }
        catch (Exception ex)
        {
            Log("Không tải được danh sách giọng: " + ex.Message);
            this.ShowErrorTip("Không tải được danh sách giọng");
        }
        finally
        {
            btnLoadVoices.Enabled = !rbPiper.Checked;
        }
    }

    private async Task PreviewAsync()
    {
        if (string.IsNullOrWhiteSpace(txtPreview.Text)) return;
        btnPreview.Enabled = false;
        try
        {
            var o = BuildOptions(engineOnly: true);
            var wav = await Task.Run(() => DubPipeline.PreviewAsync(o, txtPreview.Text.Trim(), CancellationToken.None));
            _player?.Stop();
            _player?.Dispose();
            _player = new SoundPlayer(wav);
            _player.Play();
        }
        catch (Exception ex)
        {
            Log("Nghe thử lỗi: " + ex.Message);
            this.ShowErrorTip("Nghe thử lỗi - xem log");
        }
        finally
        {
            btnPreview.Enabled = true;
        }
    }

    private async Task StartAsync()
    {
        Options o;
        try
        {
            o = BuildOptions();
        }
        catch (ArgumentException ex)
        {
            this.ShowWarningDialog(ex.Message);
            return;
        }

        if (File.Exists(o.Output) && !this.ShowAskDialog($"File đã tồn tại, ghi đè?\n{o.Output}")) return;

        SaveSettings();
        SetRunning(true);
        txtLog.Clear();
        progress.Value = 0;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        var prog = new Progress<DubProgress>(p =>
        {
            switch (p.Stage)
            {
                case DubStage.Preparing:
                    lblStatus.Text = "Đang chuẩn bị...";
                    break;
                case DubStage.Synthesizing:
                    progress.Value = p.Total == 0 ? 0 : (int)(p.Done * 90.0 / p.Total);
                    lblStatus.Text = $"Đang đọc: {p.Done}/{p.Total} câu";
                    break;
                case DubStage.Writing:
                    progress.Value = 92;
                    lblStatus.Text = "Đang ghép track giọng đọc...";
                    break;
                case DubStage.Muxing:
                    progress.Value = 95;
                    lblStatus.Text = o.AudioOnly ? "Đang xuất file âm thanh..." : "Đang ghép vào video...";
                    break;
                case DubStage.Done:
                    progress.Value = 100;
                    break;
            }
        });

        try
        {
            var result = await Task.Run(() => new DubPipeline(o, Log, prog).RunAsync(token), token);
            _lastOutput = result.Output;
            btnOpen.Enabled = true;
            lblStatus.Text = $"Xong trong {result.Elapsed:mm\\:ss} - {result.Cues} câu, {result.SpedUp} câu tăng tốc" +
                             (result.Failed > 0 ? $", {result.Failed} câu lỗi (chạy lại để thử lại)" : "");
            if (result.Failed > 0) this.ShowWarningTip($"Xong, nhưng {result.Failed} câu lỗi");
            else this.ShowSuccessTip("Hoàn tất!");
        }
        catch (OperationCanceledException)
        {
            lblStatus.Text = "Đã dừng. Các câu đã đọc được lưu trong cache, chạy lại sẽ tiếp tục.";
            Log("Đã dừng.");
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Lỗi - xem chi tiết bên dưới";
            Log("Lỗi: " + ex.Message);
            this.ShowErrorDialog(ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetRunning(false);
        }
    }

    private void SetRunning(bool running)
    {
        foreach (var c in _inputs) c.Enabled = !running;
        cboVoice.Enabled = !running;
        trkDuck.Enabled = !running && !chkReplace.Checked;
        cboBitrate.Enabled = !running;
        btnStart.Enabled = !running;
        btnPreview.Enabled = !running;
        btnLoadVoices.Enabled = !running && !rbPiper.Checked;
        btnStop.Enabled = running;
        if (running) btnOpen.Enabled = false;
    }

    private void OpenOutputFolder()
    {
        if (_lastOutput is null || !File.Exists(_lastOutput)) return;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_lastOutput}\"") { UseShellExecute = true });
    }

    private void Log(string message)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(() => Log(message));
            return;
        }
        txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        txtLog.ScrollToCaret();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_cts is not null)
        {
            if (!this.ShowAskDialog("Đang xử lý. Dừng và thoát?")) { e.Cancel = true; return; }
            _cts.Cancel();
        }
        SaveSettings();
        _player?.Dispose();
    }
}
