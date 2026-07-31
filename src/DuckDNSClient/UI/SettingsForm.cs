namespace DuckDNSClient;

internal sealed class SettingsForm : Form
{
    private readonly TextBox _domainTextBox = new();
    private readonly TextBox _tokenTextBox = new();
    private readonly CheckBox _showTokenCheckBox = new();
    private readonly NumericUpDown _intervalNumericUpDown = new();
    private readonly CheckBox _startWithWindowsCheckBox = new();
    private readonly Button _updateNowButton = new();
    private readonly Label _generalStatusLabel = new();
    private readonly Label _ipv4StatusLabel = new();
    private readonly Label _ipv6StatusLabel = new();
    private readonly ListBox _logListBox = new();
    private readonly Func<AppConfig, Task<UpdateResult>> _updateNowAsync;

    public AppConfig? SavedConfig { get; private set; }

    public SettingsForm(
        AppConfig config,
        UpdateResult? lastUpdateResult,
        string lastUpdateSource,
        IReadOnlyList<UpdateLogEntry> recentLogEntries,
        Func<AppConfig, Task<UpdateResult>> updateNowAsync)
    {
        _updateNowAsync = updateNowAsync;
        Text = "DuckDNS 客户端设置";
        ClientSize = new Size(640, 580);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9F);
        Icon = SystemIcons.Application;

        var domainLabel = new Label
        {
            Text = "域名（Domain）",
            AutoSize = true,
            Location = new Point(24, 24)
        };

        _domainTextBox.Location = new Point(24, 48);
        _domainTextBox.Size = new Size(592, 25);
        _domainTextBox.Text = config.Domain;
        _domainTextBox.PlaceholderText = "例如：my-home（无需填写 .duckdns.org）";

        var tokenLabel = new Label
        {
            Text = "Token",
            AutoSize = true,
            Location = new Point(24, 86)
        };

        _tokenTextBox.Location = new Point(24, 110);
        _tokenTextBox.Size = new Size(490, 25);
        _tokenTextBox.Text = config.Token;
        _tokenTextBox.UseSystemPasswordChar = true;

        _showTokenCheckBox.Text = "显示 Token";
        _showTokenCheckBox.AutoSize = true;
        _showTokenCheckBox.Location = new Point(522, 112);
        _showTokenCheckBox.CheckedChanged += (_, _) =>
            _tokenTextBox.UseSystemPasswordChar = !_showTokenCheckBox.Checked;

        var intervalLabel = new Label
        {
            Text = "更新间隔",
            AutoSize = true,
            Location = new Point(24, 148)
        };

        _intervalNumericUpDown.Location = new Point(24, 172);
        _intervalNumericUpDown.Size = new Size(100, 25);
        _intervalNumericUpDown.Minimum = 1;
        _intervalNumericUpDown.Maximum = 1440;
        _intervalNumericUpDown.Value = Math.Clamp(config.UpdateIntervalMinutes, 1, 1440);

        var intervalUnitLabel = new Label
        {
            Text = "分钟（1–1440）",
            AutoSize = true,
            Location = new Point(132, 175)
        };

        _startWithWindowsCheckBox.Text = "随 Windows 登录自动启动";
        _startWithWindowsCheckBox.AutoSize = true;
        _startWithWindowsCheckBox.Location = new Point(24, 214);
        LoadStartupSetting(config);

        ConfigureStatusLabel(_generalStatusLabel, new Point(24, 246));
        ConfigureStatusLabel(_ipv4StatusLabel, new Point(24, 274));
        ConfigureStatusLabel(_ipv6StatusLabel, new Point(24, 302));
        _ipv4StatusLabel.Text = "IPv4：尚未更新";
        _ipv6StatusLabel.Text = "IPv6：尚未更新";

        if (lastUpdateResult is not null)
        {
            PresentUpdateResult(lastUpdateResult, lastUpdateSource);
        }

        var logLabel = new Label
        {
            Text = "运行日志（最近 50 条）",
            AutoSize = true,
            Location = new Point(24, 338)
        };

        _logListBox.Location = new Point(24, 362);
        _logListBox.Size = new Size(592, 150);
        _logListBox.HorizontalScrollbar = true;
        _logListBox.IntegralHeight = false;
        _logListBox.Font = new Font("Consolas", 8.5F);
        foreach (var entry in recentLogEntries)
        {
            _logListBox.Items.Add(entry.ToDisplayText());
        }

        ScrollLogToEnd();

        _updateNowButton.Text = "立即更新 DNS";
        _updateNowButton.Size = new Size(104, 30);
        _updateNowButton.Location = new Point(24, 530);
        _updateNowButton.Click += UpdateNowButton_Click;

        var saveButton = new Button
        {
            Text = "保存",
            DialogResult = DialogResult.None,
            Size = new Size(88, 30),
            Location = new Point(432, 530)
        };
        saveButton.Click += SaveButton_Click;

        var cancelButton = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            Size = new Size(88, 30),
            Location = new Point(528, 530)
        };

        AcceptButton = saveButton;
        CancelButton = cancelButton;
        Controls.AddRange(
        [
            domainLabel,
            _domainTextBox,
            tokenLabel,
            _tokenTextBox,
            _showTokenCheckBox,
            intervalLabel,
            _intervalNumericUpDown,
            intervalUnitLabel,
            _startWithWindowsCheckBox,
            _generalStatusLabel,
            _ipv4StatusLabel,
            _ipv6StatusLabel,
            logLabel,
            _logListBox,
            _updateNowButton,
            saveButton,
            cancelButton
        ]);
    }

    public void ActivateExistingWindow()
    {
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Show();
        Activate();
        BringToFront();
    }

    private void LoadStartupSetting(AppConfig config)
    {
        try
        {
            _startWithWindowsCheckBox.Checked = StartupManager.IsEnabled();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLogger.Write($"Could not read startup setting: {ex.Message}");
            _startWithWindowsCheckBox.Checked = config.StartWithWindows;
        }
    }

    private static void ConfigureStatusLabel(Label label, Point location)
    {
        label.AutoSize = false;
        label.Size = new Size(592, 24);
        label.Location = location;
        label.AutoEllipsis = true;
        label.ForeColor = Color.DimGray;
    }

    private void SaveButton_Click(object? sender, EventArgs e)
    {
        if (!TryCreateConfig(out var config))
        {
            return;
        }

        try
        {
            var previousStartupState = StartupManager.IsEnabled();
            StartupManager.SetEnabled(config.StartWithWindows);
            try
            {
                ConfigStore.Save(config);
            }
            catch
            {
                StartupManager.SetEnabled(previousStartupState);
                throw;
            }

            SavedConfig = config;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) when (
            ex is IOException or
            UnauthorizedAccessException or
            System.Security.SecurityException or
            InvalidOperationException)
        {
            AppLogger.Write($"Could not save configuration: {ex.Message}");
            SetGeneralStatus("保存失败：请检查当前用户的文件或注册表权限。", Color.Firebrick);
        }
    }

    private async void UpdateNowButton_Click(object? sender, EventArgs e)
    {
        if (!TryCreateConfig(out var config))
        {
            return;
        }

        _updateNowButton.Enabled = false;
        _updateNowButton.Text = "更新 DNS 中…";
        var startedAt = DateTimeOffset.Now;
        SetGeneralStatus($"正在立即更新 DNS… {startedAt:HH:mm:ss}", Color.DimGray);
        SetProtocolStatus(
            _ipv4StatusLabel,
            $"IPv4：[{startedAt:HH:mm:ss}] 正在探测并更新…",
            UpdateOutcome.NotAttempted);
        SetProtocolStatus(
            _ipv6StatusLabel,
            $"IPv6：[{startedAt:HH:mm:ss}] 正在探测并更新…",
            UpdateOutcome.NotAttempted);

        try
        {
            var result = await _updateNowAsync(config);
            if (!IsDisposed && !Disposing)
            {
                PresentUpdateResult(result, "手动更新 DNS");
            }
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && !Disposing)
            {
                var cancelledAt = DateTimeOffset.Now;
                SetGeneralStatus(
                    $"更新失败：操作已取消。{cancelledAt:yyyy-MM-dd HH:mm:ss}",
                    Color.Firebrick);
                SetProtocolStatus(
                    _ipv4StatusLabel,
                    $"IPv4：[{cancelledAt:HH:mm:ss}] 更新失败（操作已取消）",
                    UpdateOutcome.Failure);
                SetProtocolStatus(
                    _ipv6StatusLabel,
                    $"IPv6：[{cancelledAt:HH:mm:ss}] 更新失败（操作已取消）",
                    UpdateOutcome.Failure);
            }
        }
        finally
        {
            if (!IsDisposed && !Disposing)
            {
                _updateNowButton.Enabled = true;
                _updateNowButton.Text = "立即更新 DNS";
            }
        }
    }

    public void PresentUpdateResult(UpdateResult result, string source)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => PresentUpdateResult(result, source));
            return;
        }

        var timestamp = result.CompletedAt;
        SetGeneralStatus(
            $"最后更新：{timestamp:yyyy-MM-dd HH:mm:ss}（{source}）— " +
            (result.IsSuccess ? result.Message : $"更新失败：{result.Message}"),
            result.IsSuccess ? Color.ForestGreen : Color.Firebrick);
        SetProtocolStatus(
            _ipv4StatusLabel,
            $"IPv4：[{timestamp:HH:mm:ss}] {FormatProtocolResult(result.Ipv4)}",
            result.Ipv4.Outcome);
        SetProtocolStatus(
            _ipv6StatusLabel,
            $"IPv6：[{timestamp:HH:mm:ss}] {FormatProtocolResult(result.Ipv6)}",
            result.Ipv6.Outcome);
    }

    public void AppendLogEntry(UpdateLogEntry entry)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => AppendLogEntry(entry));
            return;
        }

        _logListBox.Items.Add(entry.ToDisplayText());
        while (_logListBox.Items.Count > 50)
        {
            _logListBox.Items.RemoveAt(0);
        }

        ScrollLogToEnd();
    }

    private static string FormatProtocolResult(ProtocolUpdateResult result)
    {
        var text = result.ToDisplayText();
        var separatorIndex = text.IndexOf('：');
        return separatorIndex >= 0 ? text[(separatorIndex + 1)..] : text;
    }

    private void ScrollLogToEnd()
    {
        if (_logListBox.Items.Count > 0)
        {
            _logListBox.TopIndex = _logListBox.Items.Count - 1;
        }
    }

    private static void SetProtocolStatus(Label label, string text, UpdateOutcome outcome)
    {
        label.Text = text;
        label.ForeColor = outcome switch
        {
            UpdateOutcome.Success => Color.ForestGreen,
            UpdateOutcome.Failure => Color.Firebrick,
            _ => Color.DarkOrange
        };
    }

    private void SetGeneralStatus(string text, Color color)
    {
        _generalStatusLabel.Text = text;
        _generalStatusLabel.ForeColor = color;
    }

    private bool TryCreateConfig(out AppConfig config)
    {
        var domain = _domainTextBox.Text.Trim();
        var token = _tokenTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(token))
        {
            SetGeneralStatus("输入错误：域名和 Token 均不能为空。", Color.Firebrick);
            config = new AppConfig();
            return false;
        }

        config = new AppConfig
        {
            Domain = domain,
            Token = token,
            UpdateIntervalMinutes = Decimal.ToInt32(_intervalNumericUpDown.Value),
            StartWithWindows = _startWithWindowsCheckBox.Checked
        };
        return true;
    }
}
