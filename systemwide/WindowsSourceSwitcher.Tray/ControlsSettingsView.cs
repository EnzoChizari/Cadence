using WindowsSourceSwitcher.Tray.Audio;

namespace WindowsSourceSwitcher.Tray;
/// <summary>Opt-in hotkey preferences; registration and actions belong to the tray host.</summary>
internal sealed class ControlsSettingsView : UserControl
{
    private readonly TableLayoutPanel _layout;
    private readonly CheckBox _hotkeysEnabled = new MinimalCheckBox()
    {
        AutoSize = true,
        Text = "Enable global hotkeys",
        AccessibleName = "Enable global hotkeys",
        AccessibleDescription = "Enable the listed shortcuts while " + Program.ProductName + " is running. Disabled by default."
    };
    private readonly Label _hotkeyStatus = new()
    {
        AutoSize = true,
        MaximumSize = new Size(414, 0),
        Text = "Hotkeys are disabled.",
        AccessibleName = "Global hotkey status"
    };
    private readonly Button _retryHotkeys = new()
    {
        AutoSize = true,
        Text = "Retry hotkeys",
        AccessibleName = "Retry global hotkey registration",
        AccessibleDescription = "Try registering enabled shortcuts again after a shortcut conflict is resolved.",
        Enabled = false
    };
    private bool _rendering;
    private readonly int _detectionRow;
    private readonly TableLayoutPanel _detectionLayout;
    private FlowLayoutPanel? _fooyinSetup;
    private Label? _fooyinStatus;
    private readonly CheckBox _fullscreen = new MinimalCheckBox() { AutoSize = true,
        Text = "Fullscreen app priority", AccessibleName = "Fullscreen app priority" };
    private readonly Label _fullscreenStatus = new() { AutoSize = true, MaximumSize = new Size(414, 0),
        AccessibleName = "Fullscreen priority status", Text = "Fullscreen app priority is off." };
    private readonly CheckBox _autoFavorites = new MinimalCheckBox() { AutoSize = true,
        Text = "Auto-switch by source priority", AccessibleName = "Auto-switch by source priority" };
    private readonly CheckBox _filterBriefSounds = new MinimalCheckBox() { AutoSize = true,
        Text = "Filter brief sounds", AccessibleName = "Filter brief sounds", Margin = new Padding(3, 12, 3, 3) };
    private readonly Label _autoFavoriteStatus = new() { AutoSize = true, MaximumSize = new Size(414, 0),
        AccessibleName = "Automatic favorite switching status", Text = "Automatic favorite switching is off." };
    private readonly CheckBox _browserEnabled = new MinimalCheckBox() { AutoSize = true, Text = "Enable browser tab integration" };
    private readonly Button _registerBrowser = new() { AutoSize = true, Text = "Register browser helper" };
    private readonly Label _browserStatus = new() { AutoSize = true, MaximumSize = new Size(414, 0) };
    private readonly Label _outputCapabilities = new() { AutoSize = true, MaximumSize = new Size(414, 0) };
    private readonly ToolTip _statusTips = new();
    private readonly Label _updateStatus = new() { AutoSize = true, MaximumSize = new Size(414, 0), Text = "Ready to check for updates." };
    private readonly Button _checkUpdate = new() { AutoSize = true, Text = "Check for updates" };
    private readonly Button _installUpdate = new() { AutoSize = true, Text = "Update", Enabled = false };
    public event Action? UpdateCheckRequested;
    public event Action? UpdateInstallRequested;
    public event Action<bool>? GlobalHotkeysChanged;
    public event Action<bool>? FavoriteAutoSwitchChanged;
    public event Action<bool>? FilterBriefSoundsChanged;
    public event Action<bool>? FullscreenAutoSwitchChanged;
    public event Action? HotkeyRetryRequested;
    public event Action<bool>? BrowserIntegrationChanged;
    public event Action? BrowserRegistrationRequested;
    public ControlsSettingsView() : this(PortableUpdateInstaller.CanInstall) { }

    internal ControlsSettingsView(bool showUpdates)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Dock = DockStyle.Fill;
        AutoScroll = true;
        foreach (var status in new[] { _autoFavoriteStatus, _fullscreenStatus })
        {
            status.AutoSize = false;
            status.AutoEllipsis = true;
            status.Dock = DockStyle.Top;
            status.Height = 2 * status.Font.Height + 4;
        }
        _layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            Padding = new Padding(16, 0, 16, 16), ColumnCount = 1, RowCount = 0 };
        _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        TableLayoutPanel? section = null;
        void Add(Control control, bool fixedHeight = false)
        {
            var row = section!.RowCount++;
            section.RowStyles.Add(fixedHeight
                ? new RowStyle(SizeType.Absolute, control.Height + control.Margin.Vertical)
                : new RowStyle(SizeType.AutoSize));
            section.Controls.Add(control, 0, row);
        }
        void Section(string title)
        {
            var card = new SectionCard { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            section = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = 0, Margin = Padding.Empty };
            section.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.Controls.Add(section);
            var row = _layout.RowCount++;
            _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _layout.Controls.Add(card, 0, row);
            Add(new Label { AutoSize = true, Text = title, Font = new Font(Font.FontFamily, 11, FontStyle.Bold), Margin = new Padding(0, 0, 0, 12) });
        }
        void Note(string text) => Add(new Label { AutoSize = true, MaximumSize = new Size(414, 0),
            ForeColor = Color.DimGray, Text = text, Margin = new Padding(0, 5, 0, 8) });
        if (showUpdates)
        {
            Section("Updates");
            Add(_updateStatus);
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            actions.Controls.AddRange([_checkUpdate, _installUpdate]);
            Add(actions);
            _checkUpdate.Click += (_, _) => UpdateCheckRequested?.Invoke();
            _installUpdate.Click += (_, _) => UpdateInstallRequested?.Invoke();
        }
        Section("Automatic source selection");
        Add(_autoFavorites);
        Note("Favorites take priority over pins, then regular apps. Release master stops automatic following.");
        Add(_autoFavoriteStatus, fixedHeight: true);
        Add(_filterBriefSounds);
        Note("Wait 2 seconds for regular apps that only show Windows audio activity. Favorites, pins and apps reporting playback switch after 0.5 seconds.");
        _fullscreen.Margin = new Padding(0, 16, 0, 4);
        Add(_fullscreen);
        Note("Prioritize any foreground fullscreen app with active audio. On exit, return to automatic priority or the previous master. Manual selection and Release take precedence.");
        Add(_fullscreenStatus, fixedHeight: true);
        Section("Rate detection");
        // The actual preference controls are supplied by SourcePopup, preserving their event ownership.
        _detectionLayout = section!;
        _detectionRow = _detectionLayout.RowCount;
        _detectionLayout.RowCount += 4;
        _detectionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _detectionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _detectionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _detectionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Note("Stream rates describe PCM sent to Windows. Apple Music catalog rates are estimates; original media remains unverified.");
        Note("Auto depth is experimental. Spotify uses its open File quality card. Unknown depth keeps the current output. Use Master bit depth to save an exact value.");
        Section("Output capabilities");
        Add(_outputCapabilities);
        Note("Highest probed PCM rate at each depth for the selected output and channel count. Playback follows the source format within these limits.");
        Section("Keyboard shortcuts");
        Add(_hotkeysEnabled);
        Note("Shortcuts work while the window is hidden.");
        var shortcuts = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            ColumnCount = 2, RowCount = 6, Margin = new Padding(0, 8, 0, 6) };
        shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174));
        shortcuts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddShortcut(shortcuts, 0, "Ctrl + Alt + Shift + O", "Open Sources");
        AddShortcut(shortcuts, 1, "Ctrl + Alt + Shift + M", "Open Mixer");
        AddShortcut(shortcuts, 2, "Ctrl + Alt + Shift + Left", "Previous active favorite");
        AddShortcut(shortcuts, 3, "Ctrl + Alt + Shift + Right", "Next active favorite");
        AddShortcut(shortcuts, 4, "Ctrl + Alt + Shift + R", "Release master");
        AddShortcut(shortcuts, 5, "Ctrl + Alt + Shift + F", "Toggle fullscreen priority");
        Add(shortcuts);
        Note("Favorites without an active Windows audio session are skipped. Some paused apps keep their session active. Shortcut conflicts are shown below.");
        Add(_hotkeyStatus);
        _retryHotkeys.Margin = new Padding(0, 8, 0, 0);
        Add(_retryHotkeys);
        if (BrowserBridgeInstaller.IsAvailable(AppContext.BaseDirectory))
        {
            Section("Browser integration");
            Add(_browserEnabled);
            Add(_registerBrowser);
            Add(_browserStatus);
            Note("Load Cadence Tab Link from browser/chromium. Choose Chrome or Helium as master in Sources, then follow a tab.");
        }
        Controls.Add(_layout);
        Layout += (_, _) => MinimalDarkTheme.QueueScrollRedraw(this);
        // Focusing a child can move the content without a layout or scroll event.
        _layout.LocationChanged += (_, _) => MinimalDarkTheme.QueueScrollRedraw(this);
        _hotkeysEnabled.CheckedChanged += (_, _) =>
        {
            _retryHotkeys.Enabled = _hotkeysEnabled.Checked;
            if (!_rendering) GlobalHotkeysChanged?.Invoke(_hotkeysEnabled.Checked);
        };
        _retryHotkeys.Click += (_, _) => { if (!_rendering && _retryHotkeys.Enabled) HotkeyRetryRequested?.Invoke(); };
        _autoFavorites.CheckedChanged += (_, _) => { if (!_rendering) FavoriteAutoSwitchChanged?.Invoke(_autoFavorites.Checked); };
        _filterBriefSounds.CheckedChanged += (_, _) => { if (!_rendering) FilterBriefSoundsChanged?.Invoke(_filterBriefSounds.Checked); };
        _fullscreen.CheckedChanged += (_, _) => { if (!_rendering) FullscreenAutoSwitchChanged?.Invoke(_fullscreen.Checked); };
        _browserEnabled.CheckedChanged += (_, _) => { if (!_rendering) BrowserIntegrationChanged?.Invoke(_browserEnabled.Checked); };
        _registerBrowser.Click += (_, _) => BrowserRegistrationRequested?.Invoke();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible)
        {
            base.OnVisibleChanged(e);
            return;
        }

        // Each nested auto-sized section reports its preferred size when the tab
        // becomes visible. Measure the full page once after they have all settled.
        SuspendLayout();
        _layout.SuspendLayout();
        try { base.OnVisibleChanged(e); }
        finally
        {
            _layout.ResumeLayout(performLayout: true);
            ResumeLayout(performLayout: true);
        }
    }

    public void SetDetectionControls(CheckBox streamDetection, CheckBox catalog, CheckBox appleAutoRead, CheckBox followBits)
    {
        _detectionLayout.Controls.Add(streamDetection, 0, _detectionRow);
        _detectionLayout.Controls.Add(catalog, 0, _detectionRow + 1);
        _detectionLayout.Controls.Add(appleAutoRead, 0, _detectionRow + 2);
        _detectionLayout.Controls.Add(followBits, 0, _detectionRow + 3);
    }
    public void Render(bool hotkeysEnabled, bool browserEnabled = false, bool favoriteAutoSwitchEnabled = false,
        bool fullscreenAutoSwitchEnabled = false, bool filterBriefSounds = true)
    {
        _rendering = true;
        try
        {
            _hotkeysEnabled.Checked = hotkeysEnabled;
            _retryHotkeys.Enabled = hotkeysEnabled;
            _autoFavorites.Checked = favoriteAutoSwitchEnabled;
            _filterBriefSounds.Checked = filterBriefSounds;
            _filterBriefSounds.Enabled = favoriteAutoSwitchEnabled;
            _fullscreen.Checked = fullscreenAutoSwitchEnabled;
            _browserEnabled.Checked = browserEnabled;
        }
        finally { _rendering = false; }
    }
    public void SetFooyinReport(string? path, string? status)
    {
        if (path is null || status is null)
        {
            if (_fooyinSetup is not null) _fooyinSetup.Visible = false;
            return;
        }

        // Only create these controls when Fooyin has been selected as master.
        if (_fooyinSetup is null)
        {
            _fooyinSetup = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 10, 0, 0) };
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            // Changing the report must not resize the card and scroll back to
            // the first focused checkbox while the user is following setup.
            var width = LogicalToDeviceUnits(410);
            _fooyinStatus = new Label { Width = width, Height = 2 * Font.Height + 4,
                AutoEllipsis = true, AccessibleName = "Fooyin report status" };
            var feedback = new Label { Width = width, Height = Font.Height + 4, AutoEllipsis = true };
            void CopyButton(string title, string value, string message)
            {
                var button = new Button { AutoSize = true, Text = title };
                button.Click += (_, _) =>
                {
                    try { Clipboard.SetText(value); feedback.Text = message; }
                    catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
                    { feedback.Text = "Clipboard busy. Try again."; }
                };
                actions.Controls.Add(button);
            }
            CopyButton("Copy file path", path, "Copied. Paste into Fooyin’s Path field.");
            CopyButton("Copy format", FooyinFormatReport.Template, "Copied. Paste into Fooyin’s Format field.");
            _fooyinSetup.Controls.AddRange([
                new Label { AutoSize = true, Text = "Fooyin Now Playing", Font = new Font(Font, FontStyle.Bold),
                    Margin = new Padding(3, 0, 3, 4) },
                _fooyinStatus,
                new Label { AutoSize = true, MaximumSize = new Size(width, 0), ForeColor = Color.DimGray,
                    Margin = new Padding(3, 0, 3, 5),
                    Text = "In Fooyin, open Settings → Playback → Now Playing.\n"
                        + "1. Check Enabled and File. Leave Append off.\n"
                        + "2. Paste the path and format using the buttons below.\n"
                        + "3. Enable Track changes, Play and pause, Stop and Every second." },
                actions, feedback]);
            var row = _detectionLayout.RowCount++;
            _detectionLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _detectionLayout.Controls.Add(_fooyinSetup, 0, row);
        }
        _fooyinStatus!.Text = status;
        _fooyinSetup.Visible = true;
    }

    public void SetUpdateStatus(string text, bool canCheck, bool canInstall)
    {
        _updateStatus.Text = text;
        _checkUpdate.Enabled = canCheck;
        _installUpdate.Enabled = canInstall;
    }
    public void SetHotkeyStatus(string status) => _hotkeyStatus.Text = status;
    public void SetOutputCapabilities(string capabilities) => _outputCapabilities.Text = capabilities;
    public void SetBrowserStatus(string status) => _browserStatus.Text = status;
    public void SetFavoriteAutoSwitchStatus(string status) => SetPriorityStatus(_autoFavoriteStatus, status);
    public void SetFullscreenStatus(string status) => SetPriorityStatus(_fullscreenStatus, status);
    private void SetPriorityStatus(Label label, string status)
    {
        if (label.Text == status) return;
        label.Text = status;
        _statusTips.SetToolTip(label, status);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _statusTips.Dispose();
        base.Dispose(disposing);
    }
    private static void AddShortcut(TableLayoutPanel layout, int row, string chord, string action)
    {
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { AutoSize = true, Text = chord, Margin = new Padding(0, 4, 6, 4) }, 0, row);
        layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(232, 0), Text = action,
            Margin = new Padding(0, 4, 0, 4) }, 1, row);
    }
}
