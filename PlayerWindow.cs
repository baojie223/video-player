using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed class PlayerWindow : Form
{
    internal static readonly Color AccentColor = Color.FromArgb(110, 230, 190);
    internal static readonly Color SidebarColor = Color.FromArgb(25, 33, 44);
    private static readonly Color Background = Color.FromArgb(17, 23, 32);
    private static readonly Color Canvas = Color.FromArgb(9, 12, 17);
    private static readonly Color Ink = Color.FromArgb(240, 244, 249);
    private static readonly Color Secondary = Color.FromArgb(169, 184, 202);
    private static readonly Color ButtonColor = Color.FromArgb(38, 49, 64);
    private static readonly string[] Rates = { "0.75", "1", "1.25", "1.5", "1.75", "2" };
    private const int DefaultVolume = 100;

    private readonly Panel header = new Panel();
    private readonly Panel sidebar = new Panel();
    private readonly Panel surface = new Panel();
    private readonly Label title = MakeLabel(15, Ink, FontStyle.Bold);
    private readonly Label placeholder = MakeLabel(13, Secondary);
    private readonly Label count = MakeLabel(9, Secondary);
    private readonly Label clock = MakeLabel(9, Secondary);
    private readonly TreeView playlist = new TreeView();
    private readonly Timeline timeline = new Timeline();
    private readonly Timer timer = new Timer { Interval = 180 };
    private readonly ContextMenuStrip choices = new ContextMenuStrip();
    private readonly Button previous;
    private readonly Button play;
    private readonly Button next;
    private readonly Button speed;
    private readonly Button subtitles;
    private readonly Button sound;
    private readonly Button fullscreenButton;
    private readonly string initialPath;
    private readonly Dictionary<string, int> externalTracks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private List<VideoItem> items = new List<VideoItem>();
    private VlcPlayer vlc;
    private string directory;
    private TreeNode currentFolder;
    private int current = -1;
    private bool opened;
    private bool configureNewMedia;
    private int volume = DefaultVolume;
    private int beforeMute = DefaultVolume;
    private float rate = 1;
    private string preferredLanguage = "zh";
    private bool preferExternal;
    private SubtitleFile pendingSubtitle;
    private DateTime subtitleDeadline;
    private HashSet<int> previousSubtitleIds;
    private bool fullscreen;
    private Rectangle windowBounds;
    private FormWindowState windowState;

    public PlayerWindow(string path)
    {
        SuspendLayout();
        initialPath = path;
        Text = "本地视频播放器";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1160, 720);
        MinimumSize = new Size(815, 520);
        Font = new Font("Microsoft YaHei UI", 9f);
        BackColor = Background;
        ForeColor = Ink;

        header.Dock = DockStyle.Top;
        header.Height = 66;
        header.Padding = new Padding(22, 0, 16, 0);
        title.Text = "本地视频播放器";
        title.Dock = DockStyle.Fill;
        title.AutoEllipsis = true;
        var files = MakeButton("打开文件", 92, PickVideo);
        var folders = MakeButton("打开文件夹", 104, PickFolder);
        header.Controls.Add(title);
        header.Controls.Add(MakeButtonRow(DockStyle.Right, new Padding(0, 15, 0, 0), files, folders));

        sidebar.Dock = DockStyle.Right;
        sidebar.Width = 306;
        sidebar.BackColor = SidebarColor;
        sidebar.Padding = new Padding(12, 12, 12, 10);
        var listHeader = new Panel { Height = 40, Dock = DockStyle.Top, Padding = new Padding(6, 0, 6, 6) };
        var listTitle = MakeLabel(11, Ink, FontStyle.Bold);
        listTitle.Text = "播放列表";
        listTitle.Dock = DockStyle.Fill;
        count.TextAlign = ContentAlignment.MiddleRight;
        count.Width = 104;
        count.Dock = DockStyle.Right;
        listHeader.Controls.Add(listTitle);
        listHeader.Controls.Add(count);
        playlist.Dock = DockStyle.Fill;
        playlist.BorderStyle = BorderStyle.None;
        playlist.BackColor = SidebarColor;
        playlist.ForeColor = Ink;
        playlist.AccessibleName = "播放列表";
        playlist.HideSelection = false;
        playlist.ShowNodeToolTips = true;
        playlist.ShowLines = false;
        playlist.FullRowSelect = true;
        playlist.NodeMouseClick += (sender, e) =>
        {
            if (e.Button == MouseButtons.Left && playlist.HitTest(e.Location).Location != TreeViewHitTestLocations.PlusMinus)
                ActivateNode(e.Node);
        };
        sidebar.Controls.Add(playlist);
        sidebar.Controls.Add(listHeader);

        surface.Dock = DockStyle.Fill;
        surface.BackColor = Color.Black;
        surface.Visible = false;
        surface.HandleCreated += (sender, e) => { if (vlc != null) vlc.AttachVideoWindow(surface.Handle); };
        surface.MouseClick += (sender, e) => { if (e.Button == MouseButtons.Left) TogglePlayback(); };
        placeholder.Text = "打开一个视频，或选择包含视频的文件夹";
        placeholder.TextAlign = ContentAlignment.MiddleCenter;
        placeholder.Dock = DockStyle.Fill;
        placeholder.Click += (sender, e) => { if (!opened) TogglePlayback(); };
        var stage = new Panel { Dock = DockStyle.Fill, BackColor = Canvas };
        stage.Controls.Add(surface);
        stage.Controls.Add(placeholder);

        previous = MakeButton("上一集", 68, () => OpenEpisode(current - 1));
        play = MakeButton("播放", 80, TogglePlayback, true);
        next = MakeButton("下一集", 68, () => OpenEpisode(current + 1));
        speed = MakeButton("1×", 56, ShowRates);
        subtitles = MakeButton("字幕", 104, ShowSubtitles);
        sound = MakeButton("音量 " + DefaultVolume + "%", 88, ShowVolume);
        fullscreenButton = MakeButton("全屏", 72, ToggleFullscreen);
        clock.Text = "00:00 / 00:00";
        clock.Width = 140;
        clock.Height = 34;
        clock.Margin = new Padding(9, 0, 0, 0);
        var transport = new Panel { Dock = DockStyle.Fill };
        transport.Controls.Add(MakeButtonRow(DockStyle.Left, Padding.Empty, previous, play, next, clock));
        transport.Controls.Add(MakeButtonRow(DockStyle.Right, Padding.Empty, speed, subtitles, sound, fullscreenButton));
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 76, BackColor = SidebarColor, Padding = new Padding(16, 4, 10, 8) };
        timeline.Height = 27;
        timeline.Dock = DockStyle.Top;
        timeline.SeekRequested += Seek;
        footer.Controls.Add(transport);
        footer.Controls.Add(timeline);

        choices.BackColor = SidebarColor;
        choices.ForeColor = Ink;
        choices.Font = Font;
        choices.Renderer = new ToolStripProfessionalRenderer(new MenuColors());

        Controls.Add(stage);
        Controls.Add(sidebar);
        Controls.Add(footer);
        Controls.Add(header);
        timer.Tick += (sender, e) => RefreshPlayback();
        UpdateNavigation();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ResumeLayout(true);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Rectangle workArea = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, workArea.Width), Math.Min(MinimumSize.Height, workArea.Height));
        if (Width > workArea.Width || Height > workArea.Height)
        {
            Size = new Size(Math.Min(Width, workArea.Width), Math.Min(Height, workArea.Height));
            Location = new Point(workArea.Left + (workArea.Width - Width) / 2, workArea.Top + (workArea.Height - Height) / 2);
        }
        playlist.ItemHeight = (int)Math.Round(30 * CreateGraphicsDpiScale());
        try { vlc = new VlcPlayer(surface.Handle); }
        catch (Exception error)
        {
            if (!(error is InvalidOperationException || error is DllNotFoundException || error is EntryPointNotFoundException || error is BadImageFormatException)) throw;
            string message = error is InvalidOperationException ? error.Message : "无法加载 VLC 3.x（64 位）播放引擎。";
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
            return;
        }

        if (File.Exists(initialPath))
        {
            string path = Path.GetFullPath(initialPath);
            LoadFolder(Path.GetDirectoryName(path), path);
        }
        else
        {
            string folder = Directory.Exists(initialPath) ? Path.GetFullPath(initialPath) : VideoLibrary.DefaultFolder();
            if (folder != null) LoadFolder(folder, null);
        }
        timer.Start();
    }

    private float CreateGraphicsDpiScale()
    {
        using (Graphics graphics = CreateGraphics()) return graphics.DpiY / 96f;
    }

    private void PickVideo()
    {
        using (var dialog = new OpenFileDialog { Title = "打开视频", Filter = VideoLibrary.VideoFilter, InitialDirectory = directory, RestoreDirectory = true })
            if (dialog.ShowDialog(this) == DialogResult.OK) LoadFolder(Path.GetDirectoryName(dialog.FileName), dialog.FileName);
    }

    private void PickFolder()
    {
        using (var dialog = new FolderBrowserDialog { Description = "选择视频文件夹", SelectedPath = directory ?? String.Empty, ShowNewFolderButton = false })
            if (dialog.ShowDialog(this) == DialogResult.OK) LoadFolder(dialog.SelectedPath, null);
    }

    private void LoadFolder(string folder, string selectedFile)
    {
        VideoFolder scanned;
        try { scanned = VideoLibrary.Read(folder, selectedFile); }
        catch (IOException error) { ShowError("无法读取视频文件夹。\n" + error.Message); return; }
        catch (UnauthorizedAccessException) { ShowError("没有权限读取该文件夹。"); return; }

        vlc.Stop();
        directory = folder;
        items = scanned.Videos;
        int videoCount = 0;
        currentFolder = CreateFolderNode(scanned, ref videoCount);
        playlist.BeginUpdate();
        playlist.Nodes.Clear();
        playlist.Nodes.Add(currentFolder);
        currentFolder.Expand();
        count.Text = videoCount + " 个视频";
        int selected = items.FindIndex(item => String.Equals(item.FilePath, selectedFile, StringComparison.OrdinalIgnoreCase));
        current = items.Count == 0 ? -1 : Math.Max(selected, 0);
        playlist.SelectedNode = current >= 0 ? currentFolder.Nodes[items[current].FilePath] : currentFolder;
        playlist.EndUpdate();
        opened = false;
        title.Text = current >= 0 ? items[current].Title : "本地视频播放器";
        ShowPlaceholder(current >= 0 ? "点击播放开始观看" :
            (videoCount > 0 ? "展开文件夹，选择一个视频" : "这个文件夹里没有可播放的视频"));
        UpdateNavigation();
        if (selected >= 0) OpenEpisode(selected);
    }

    private static TreeNode CreateFolderNode(VideoFolder folder, ref int videoCount)
    {
        var node = new TreeNode(folder.Name) { Tag = folder, ToolTipText = folder.Name };
        foreach (VideoFolder child in folder.Subfolders) node.Nodes.Add(CreateFolderNode(child, ref videoCount));
        foreach (VideoItem video in folder.Videos)
            node.Nodes.Add(new TreeNode(video.Title) { Name = video.FilePath, Tag = video, ToolTipText = Path.GetFileName(video.FilePath) });
        videoCount += folder.Videos.Count;
        return node;
    }

    private void ActivateNode(TreeNode node)
    {
        if (node == null) return;
        var video = node.Tag as VideoItem;
        if (video == null) { node.Toggle(); return; }
        if (opened && current >= 0 && items[current] == video) return;
        currentFolder = node.Parent;
        items = ((VideoFolder)currentFolder.Tag).Videos;
        OpenEpisode(items.IndexOf(video));
    }

    private void OpenEpisode(int index)
    {
        if (index < 0 || index >= items.Count) return;
        current = index;
        TreeNode node = currentFolder.Nodes[items[index].FilePath];
        playlist.SelectedNode = node;
        node.EnsureVisible();
        title.Text = items[index].Title;
        pendingSubtitle = null;
        externalTracks.Clear();
        timeline.UpdatePosition(0, 0);
        clock.Text = "00:00 / 00:00";
        placeholder.Visible = false;
        surface.Visible = true;
        configureNewMedia = true;
        subtitles.Text = "字幕";
        opened = vlc.Open(items[index]);
        if (!opened) ShowPlaceholder("无法播放这个视频，请确认文件可以在本机打开");
        UpdateNavigation();
        play.Text = opened ? "载入中" : "播放";
    }

    private void TogglePlayback()
    {
        if (current < 0) return;
        switch (vlc.State)
        {
            case PlaybackState.Playing:
                if (opened) { vlc.SetPaused(true); return; }
                break;
            case PlaybackState.Paused:
                if (opened) { vlc.SetPaused(false); return; }
                break;
            case PlaybackState.Opening:
            case PlaybackState.Buffering:
                if (opened) return;
                break;
        }
        OpenEpisode(current);
    }

    private void RefreshPlayback()
    {
        if (!opened) return;
        PlaybackState state = vlc.State;
        if (state == PlaybackState.Error)
        {
            opened = false;
            ShowPlaceholder("无法播放这个视频，请确认文件可以在本机打开");
            UpdateNavigation();
            return;
        }
        if (state == PlaybackState.Ended)
        {
            opened = false;
            if (current + 1 < items.Count) OpenEpisode(current + 1);
            else
            {
                ShowPlaceholder("播放结束 · 点击重新播放");
                UpdateNavigation();
            }
            return;
        }

        bool ready = state == PlaybackState.Playing || state == PlaybackState.Paused;
        play.Text = ready ? (state == PlaybackState.Playing ? "暂停" : "播放") : "载入中";
        if (configureNewMedia && ready && vlc.Duration > 0)
        {
            configureNewMedia = false;
            vlc.SetVolume(volume);
            vlc.SetRate(rate);
            ApplySubtitlePreference();
        }
        if (ready) ResolvePendingSubtitle();
        subtitles.Enabled = ready && pendingSubtitle == null;
        if (ready && pendingSubtitle == null)
        {
            int id = vlc.ActiveSubtitle;
            string externalPath = externalTracks.FirstOrDefault(entry => entry.Value == id).Key;
            SubtitleFile file = externalPath == null ? null : items[current].Subtitles.Find(entry => String.Equals(entry.FilePath, externalPath, StringComparison.OrdinalIgnoreCase));
            SubtitleTrack track = externalPath == null && id >= 0 ? vlc.GetSubtitles().Find(entry => entry.Id == id) : null;
            string lang = file != null ? LanguageCode(file.Language) : (track == null ? null : TrackLanguage(track.Name));
            subtitles.Text = lang == null ? "字幕" : "字幕 · " + LanguageLabel(lang);
        }
        long duration = Math.Max(0, vlc.Duration);
        long position = Math.Min(duration, Math.Max(0, vlc.Time));
        timeline.Enabled = vlc.CanSeek;
        timeline.UpdatePosition(position, duration);
        clock.Text = TimeLabel(timeline.IsScrubbing ? timeline.Position : position) + " / " + TimeLabel(duration);
    }

    private void ApplySubtitlePreference()
    {
        if (preferredLanguage == "off") { vlc.SetSubtitle(-1); return; }
        var tracks = vlc.GetSubtitles();
        var files = items[current].Subtitles;
        SubtitleFile matchingFile = files.Find(file => LanguageCode(file.Language) == preferredLanguage);
        if (preferExternal && matchingFile != null) { LoadSubtitle(matchingFile); return; }
        SubtitleTrack matchingTrack = tracks.Find(track => TrackLanguage(track.Name) == preferredLanguage);
        if (matchingTrack != null) vlc.SetSubtitle(matchingTrack.Id);
        else if (tracks.Count == 0 && files.Count > 0) LoadSubtitle(matchingFile ?? files[0]);
    }

    private void ShowSubtitles()
    {
        choices.Items.Clear();
        int active = vlc.ActiveSubtitle;
        AddChoice("关闭字幕", active == -1, () => SetTrack(-1, "off", false));
        var embedded = vlc.GetSubtitles().Where(track => !externalTracks.ContainsValue(track.Id)).ToList();
        foreach (SubtitleTrack track in embedded)
        {
            string language = TrackLanguage(track.Name);
            string name = language == null ? track.Name : LanguageLabel(language);
            if (language != null && embedded.Count(entry => TrackLanguage(entry.Name) == language) > 1) name += " · " + track.Name;
            AddChoice("内嵌 · " + name, active == track.Id, () => SetTrack(track.Id, language, false));
        }
        var external = items[current].Subtitles.ToList();
        foreach (string path in externalTracks.Keys)
            if (!external.Any(file => String.Equals(file.FilePath, path, StringComparison.OrdinalIgnoreCase))) external.Add(new SubtitleFile(path, null));
        if (external.Count > 0) choices.Items.Add(new ToolStripSeparator());
        foreach (SubtitleFile file in external)
        {
            int id;
            string label = file.Language == null ? Path.GetFileName(file.FilePath) : LanguageLabel(file.Language);
            AddChoice("外部 · " + label, externalTracks.TryGetValue(file.FilePath, out id) && active == id, () => LoadSubtitle(file));
        }
        choices.Items.Add(new ToolStripSeparator());
        AddChoice("加载字幕文件…", false, PickSubtitle);
        ShowChoices(subtitles);
    }

    private void SetTrack(int id, string language, bool external)
    {
        if (!vlc.SetSubtitle(id)) { ShowError("无法切换到这条字幕。"); return; }
        preferredLanguage = language;
        preferExternal = external;
    }

    private void PickSubtitle()
    {
        string videoFolder = Path.GetDirectoryName(items[current].FilePath);
        using (var dialog = new OpenFileDialog { Title = "加载字幕文件", Filter = "字幕文件|*.srt;*.ass;*.ssa;*.vtt", InitialDirectory = videoFolder, RestoreDirectory = true })
            if (dialog.ShowDialog(this) == DialogResult.OK && opened) LoadSubtitle(new SubtitleFile(dialog.FileName, null));
    }

    private void LoadSubtitle(SubtitleFile file)
    {
        int id;
        if (externalTracks.TryGetValue(file.FilePath, out id)) { SetTrack(id, LanguageCode(file.Language), true); return; }
        previousSubtitleIds = new HashSet<int>(vlc.GetSubtitles().Select(track => track.Id));
        if (!vlc.AddSubtitle(file.FilePath)) { ShowError("无法加载所选字幕文件。"); return; }
        pendingSubtitle = file;
        subtitleDeadline = DateTime.UtcNow.AddSeconds(3);
        subtitles.Enabled = false;
    }

    private void ResolvePendingSubtitle()
    {
        if (pendingSubtitle == null) return;
        SubtitleTrack added = vlc.GetSubtitles().Find(track => !previousSubtitleIds.Contains(track.Id));
        if (added == null && DateTime.UtcNow < subtitleDeadline) return;
        SubtitleFile file = pendingSubtitle;
        pendingSubtitle = null;
        if (added == null) { ShowError("无法加载所选字幕文件。"); return; }
        externalTracks[file.FilePath] = added.Id;
        SetTrack(added.Id, LanguageCode(file.Language), true);
    }

    private void ShowRates()
    {
        choices.Items.Clear();
        foreach (string speedText in Rates)
        {
            float value = Single.Parse(speedText, CultureInfo.InvariantCulture);
            AddChoice(speedText + "×", rate == value, () =>
            {
                if (opened && !vlc.SetRate(value)) { ShowError("这个视频暂时无法调整倍速。"); return; }
                rate = value;
                speed.Text = speedText + "×";
            });
        }
        ShowChoices(speed);
    }

    private void ShowVolume()
    {
        choices.Items.Clear();
        foreach (int value in new[] { 0, 25, 50, 75, 100 })
            AddChoice(value == 0 ? "静音" : value + "%", volume == value, () => SetVolume(value));
        ShowChoices(sound);
    }

    private void SetVolume(int value)
    {
        if (volume > 0) beforeMute = volume;
        volume = value;
        vlc.SetVolume(value);
        sound.Text = value == 0 ? "已静音" : "音量 " + value + "%";
    }

    private void ToggleFullscreen()
    {
        SuspendLayout();
        if (!fullscreen)
        {
            Rectangle screen = Screen.FromControl(this).Bounds;
            windowState = WindowState;
            windowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = screen;
            TopMost = true;
        }
        else
        {
            TopMost = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = windowBounds;
            WindowState = windowState;
        }
        fullscreen = !fullscreen;
        header.Visible = sidebar.Visible = !fullscreen;
        fullscreenButton.Text = fullscreen ? "退出全屏" : "全屏";
        ResumeLayout(true);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (key == Keys.F11 || (key == Keys.Escape && fullscreen)) { ToggleFullscreen(); return true; }
        if (vlc == null || choices.Visible) return base.ProcessCmdKey(ref message, key);
        if (key == (Keys.Control | Keys.O)) { PickVideo(); return true; }
        if (key == Keys.Space) { TogglePlayback(); return true; }
        if (key == Keys.M) { SetVolume(volume == 0 ? beforeMute : 0); return true; }
        if (key == Keys.Enter && playlist.Focused) { ActivateNode(playlist.SelectedNode); return true; }
        if ((key == Keys.Left || key == Keys.Right) && opened && !playlist.Focused)
        {
            Seek(vlc.Time + (key == Keys.Left ? -5000 : 5000));
            return true;
        }
        return base.ProcessCmdKey(ref message, key);
    }

    private void Seek(long position)
    {
        if (opened && vlc.CanSeek) vlc.Seek(Math.Max(0, Math.Min(vlc.Duration - 1, position)));
    }

    private void ShowPlaceholder(string message)
    {
        surface.Visible = false;
        placeholder.Text = message;
        placeholder.Cursor = current >= 0 ? Cursors.Hand : Cursors.Default;
        placeholder.Visible = true;
        play.Text = "播放";
        timeline.UpdatePosition(0, 0);
        clock.Text = "00:00 / 00:00";
        subtitles.Text = "字幕";
    }

    private void UpdateNavigation()
    {
        play.Enabled = current >= 0;
        previous.Enabled = current > 0;
        next.Enabled = current >= 0 && current + 1 < items.Count;
        subtitles.Enabled = timeline.Enabled = false;
    }

    private static Label MakeLabel(float size, Color color, FontStyle style = FontStyle.Regular)
    {
        return new Label { Font = new Font("Microsoft YaHei UI", size, style), ForeColor = color, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
    }

    private static Button MakeButton(string text, int width, Action clicked, bool primary = false)
    {
        Color fill = primary ? AccentColor : ButtonColor;
        var button = new TransportButton { Text = text, Size = new Size(width, 34), Margin = new Padding(0, 0, 6, 0), FlatStyle = FlatStyle.Flat,
            BackColor = fill, ForeColor = primary ? Color.FromArgb(12, 43, 37) : Ink, Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.MouseOverBackColor = ControlPaint.Light(fill, 0.17f);
        button.Click += (sender, e) => clicked();
        return button;
    }

    private static FlowLayoutPanel MakeButtonRow(DockStyle side, Padding padding, params Control[] controls)
    {
        var row = new FlowLayoutPanel { Dock = side, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Padding = padding };
        row.Controls.AddRange(controls);
        return row;
    }

    private void AddChoice(string text, bool selected, Action clicked)
    {
        var item = new ToolStripMenuItem(text) { Checked = selected, ForeColor = Ink };
        item.Click += (sender, e) => clicked();
        choices.Items.Add(item);
    }

    private void ShowChoices(Button button) { choices.Show(button, new Point(0, 0), ToolStripDropDownDirection.AboveRight); }
    private void ShowError(string error) { MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

    private static string TrackLanguage(string name)
    {
        if (name.IndexOf("Chinese", StringComparison.OrdinalIgnoreCase) >= 0 || name.Contains("中文") || name.Contains("汉语") || name.Contains("漢語")) return "zh";
        if (name.IndexOf("English", StringComparison.OrdinalIgnoreCase) >= 0 || name.Contains("英语") || name.Contains("英語")) return "en";
        return null;
    }

    private static string LanguageCode(string language)
    {
        if (language == null) return null;
        string primary = language.Split('-', '_')[0].ToLowerInvariant();
        if (primary == "eng") return "en";
        if (primary == "zho" || primary == "chi") return "zh";
        return primary;
    }

    private static string LanguageLabel(string language)
    {
        switch (LanguageCode(language))
        {
            case "zh": return language.Equals("zh-Hans", StringComparison.OrdinalIgnoreCase) ? "简体中文" : "中文";
            case "en": return "英文";
            default: return language;
        }
    }

    private static string TimeLabel(long milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        return time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        choices.Dispose();
        if (vlc != null) { vlc.Dispose(); vlc = null; }
        base.OnFormClosed(e);
    }

    private sealed class TransportButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            e.Graphics.Clear(ButtonColor);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.FromArgb(118, 133, 151),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return SidebarColor; } }
        public override Color ImageMarginGradientBegin { get { return SidebarColor; } }
        public override Color ImageMarginGradientMiddle { get { return SidebarColor; } }
        public override Color ImageMarginGradientEnd { get { return SidebarColor; } }
        public override Color MenuItemSelected { get { return Color.FromArgb(35, 62, 60); } }
        public override Color MenuItemBorder { get { return Color.FromArgb(52, 80, 76); } }
        public override Color MenuBorder { get { return ButtonColor; } }
        public override Color CheckBackground { get { return AccentColor; } }
        public override Color CheckSelectedBackground { get { return AccentColor; } }
        public override Color SeparatorDark { get { return ButtonColor; } }
        public override Color SeparatorLight { get { return ButtonColor; } }
    }
}
