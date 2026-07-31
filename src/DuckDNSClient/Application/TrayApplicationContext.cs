namespace DuckDNSClient;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly WaitHandle _showSettingsWaitHandle;
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusMenuItem;
    private readonly ToolStripMenuItem _updateNowMenuItem;
    private readonly DuckDnsUpdater _updater = new();
    private readonly CancellationTokenSource _shutdownCancellation = new();
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private readonly System.Windows.Forms.Timer _startupTimer = new() { Interval = 1 };
    private readonly List<UpdateLogEntry> _recentLogEntries = [];
    private RegisteredWaitHandle? _activationRegistration;
    private CancellationTokenSource? _updateLoopCancellation;
    private SynchronizationContext? _uiContext;
    private SettingsForm? _settingsForm;
    private UpdateResult? _lastUpdateResult;
    private AppConfig _config;
    private DateTimeOffset? _lastSuccessAt;
    private string _lastUpdateSource = "自动更新";
    private bool _isExiting;

    public TrayApplicationContext(WaitHandle showSettingsWaitHandle)
    {
        _showSettingsWaitHandle = showSettingsWaitHandle;
        _config = ConfigStore.Load();
        RefreshStartupRegistration();

        _statusMenuItem = new ToolStripMenuItem("状态：正在启动…")
        {
            Enabled = false
        };

        _updateNowMenuItem = new ToolStripMenuItem("立即更新 DNS");
        _updateNowMenuItem.Click += async (_, _) =>
            await UpdateNowAsync(UpdateSource.TrayManual);

        var settingsMenuItem = new ToolStripMenuItem("打开设置…");
        settingsMenuItem.Click += (_, _) => ShowSettings();

        var exitMenuItem = new ToolStripMenuItem("退出");
        exitMenuItem.Click += (_, _) => ExitApplication();

        var contextMenu = new ContextMenuStrip();
        contextMenu.Items.AddRange(
        [
            _statusMenuItem,
            new ToolStripSeparator(),
            _updateNowMenuItem,
            settingsMenuItem,
            new ToolStripSeparator(),
            exitMenuItem
        ]);

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "DuckDNS 客户端",
            ContextMenuStrip = contextMenu,
            Visible = true
        };
        _notifyIcon.MouseClick += (_, eventArgs) =>
        {
            if (eventArgs.Button == MouseButtons.Left)
            {
                ShowSettings();
            }
        };
        _notifyIcon.BalloonTipClicked += (_, _) => ShowSettings();

        _startupTimer.Tick += (_, _) => StartApplication();
        _startupTimer.Start();
    }

    private void StartApplication()
    {
        _startupTimer.Stop();
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _activationRegistration = ThreadPool.RegisterWaitForSingleObject(
            _showSettingsWaitHandle,
            (_, _) => _uiContext.Post(_ => ShowSettings(), null),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        AddLog("客户端已启动。");
        // The settings window is non-modal, so scheduled updates continue while it is open.
        ShowSettings();
        RestartUpdateLoop();
    }

    private void RestartUpdateLoop()
    {
        var currentCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(_shutdownCancellation.Token);
        var previousCancellation = Interlocked.Exchange(
            ref _updateLoopCancellation,
            currentCancellation);
        previousCancellation?.Cancel();

        var intervalMinutes = Math.Clamp(_config.UpdateIntervalMinutes, 1, 1440);
        _ = RunUpdateLoopAsync(
            TimeSpan.FromMinutes(intervalMinutes),
            currentCancellation);
    }

    private async Task RunUpdateLoopAsync(
        TimeSpan updateInterval,
        CancellationTokenSource loopCancellation)
    {
        var cancellationToken = loopCancellation.Token;
        try
        {
            await UpdateNowAsync(UpdateSource.Automatic);
            using var timer = new PeriodicTimer(updateInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await UpdateNowAsync(UpdateSource.Automatic);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal schedule restart or application shutdown.
        }
        finally
        {
            loopCancellation.Dispose();
        }
    }

    private async Task UpdateNowAsync(UpdateSource source)
    {
        if (_isExiting || !await _updateLock.WaitAsync(0))
        {
            if (!_isExiting && source == UpdateSource.TrayManual)
            {
                AddLog("手动更新 DNS 未启动：已有更新正在进行。");
                ShowNotification(
                    "DuckDNS 正在更新 DNS",
                    "已有更新任务正在进行，请稍后再试。",
                    ToolTipIcon.Info);
            }

            return;
        }

        try
        {
            if (!_config.IsComplete)
            {
                SetStatus("状态：尚未配置");
                if (source == UpdateSource.TrayManual)
                {
                    AddLog("手动更新 DNS 失败：域名或 Token 尚未配置。");
                    ShowNotification(
                        "DuckDNS 更新失败",
                        "请先填写并保存域名和 Token。",
                        ToolTipIcon.Warning);
                    ShowSettings();
                }

                return;
            }

            SetUpdateInProgress(true);
            SetStatus("状态：正在更新 IPv4 / IPv6…");
            AddLog($"{GetSourceName(source)}开始。");
            if (source == UpdateSource.TrayManual)
            {
                ShowNotification(
                    "DuckDNS 正在更新 DNS",
                    "正在探测并更新 IPv4 / IPv6，请稍候。",
                    ToolTipIcon.Info);
            }

            var result = await _updater.UpdateAsync(_config, _shutdownCancellation.Token);
            if (_isExiting)
            {
                return;
            }

            _lastUpdateResult = result;
            ApplyUpdateResult(result, GetSourceName(source));
            if (source == UpdateSource.TrayManual)
            {
                ShowUpdateResultNotification(result);
            }
        }
        catch (OperationCanceledException) when (_shutdownCancellation.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        finally
        {
            SetUpdateInProgress(false);
            _updateLock.Release();
        }
    }

    private void ShowSettings()
    {
        if (_isExiting)
        {
            return;
        }

        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.ActivateExistingWindow();
            return;
        }

        var settingsForm = new SettingsForm(
            _config,
            _lastUpdateResult,
            _lastUpdateSource,
            _recentLogEntries,
            UpdateFromSettingsAsync);
        _settingsForm = settingsForm;
        settingsForm.FormClosed += (_, _) =>
        {
            if (!_isExiting && settingsForm.SavedConfig is not null)
            {
                _config = settingsForm.SavedConfig;
                AddLog("设置已保存，更新计划已重新载入。");
                RestartUpdateLoop();
            }

            if (ReferenceEquals(_settingsForm, settingsForm))
            {
                _settingsForm = null;
            }

            settingsForm.Dispose();
        };
        settingsForm.Show();
        settingsForm.ActivateExistingWindow();
    }

    private async Task<UpdateResult> UpdateFromSettingsAsync(AppConfig config)
    {
        await _updateLock.WaitAsync(_shutdownCancellation.Token);
        try
        {
            SetUpdateInProgress(true);
            SetStatus("状态：正在更新 IPv4 / IPv6…");
            AddLog("手动更新 DNS 开始（使用设置窗口中的当前配置）。");
            var result = await _updater.UpdateAsync(config, _shutdownCancellation.Token);
            _lastUpdateResult = result;
            ApplyUpdateResult(result, "手动更新 DNS");
            ShowUpdateResultNotification(result);
            return result;
        }
        finally
        {
            SetUpdateInProgress(false);
            _updateLock.Release();
        }
    }

    private void ApplyUpdateResult(UpdateResult result, string source)
    {
        _lastUpdateSource = source;
        AddLog($"{source}完成：{result.Message}。");
        AddLog(result.Ipv4.ToDisplayText());
        AddLog(result.Ipv6.ToDisplayText());
        _settingsForm?.PresentUpdateResult(result, source);

        if (result.IsSuccess)
        {
            _lastSuccessAt = result.CompletedAt;
            SetStatus($"状态：{result.Message} {result.CompletedAt:HH:mm:ss}");
            SetTrayText($"DuckDNS：{result.Message}（{result.CompletedAt:HH:mm:ss}）");
            return;
        }

        var lastSuccess = _lastSuccessAt is null
            ? string.Empty
            : $"；上次成功 {_lastSuccessAt:HH:mm:ss}";
        SetStatus(
            $"状态：更新失败：{result.Message} {result.CompletedAt:HH:mm:ss}{lastSuccess}");
        SetTrayText($"DuckDNS：更新失败：{result.Message}");
    }

    private void SetUpdateInProgress(bool isUpdating)
    {
        _updateNowMenuItem.Enabled = !isUpdating;
        _updateNowMenuItem.Text = isUpdating ? "正在更新 DNS…" : "立即更新 DNS";
    }

    private void ShowUpdateResultNotification(UpdateResult result)
    {
        var ipv4 =
            $"{GetOutcomeText(result.Ipv4)}：{result.Ipv4.DetectedAddress ?? "未探测到"}" +
            $"（{result.Ipv4.Detail}）";
        var ipv6 =
            $"{GetOutcomeText(result.Ipv6)}：{result.Ipv6.DetectedAddress ?? "未探测到"}" +
            $"（{result.Ipv6.Detail}）";
        ShowNotification(
            result.IsSuccess ? "DuckDNS 更新成功" : "DuckDNS 更新失败",
            $"IPv4 {ipv4}{Environment.NewLine}IPv6 {ipv6}",
            result.IsSuccess ? ToolTipIcon.Info : ToolTipIcon.Error);
    }

    private void ShowNotification(string title, string message, ToolTipIcon icon)
    {
        if (!_isExiting)
        {
            _notifyIcon.ShowBalloonTip(4000, title, message, icon);
        }
    }

    private void AddLog(string message)
    {
        var entry = new UpdateLogEntry(DateTimeOffset.Now, message);
        _recentLogEntries.Add(entry);
        while (_recentLogEntries.Count > 50)
        {
            _recentLogEntries.RemoveAt(0);
        }

        AppLogger.Write(message);
        _settingsForm?.AppendLogEntry(entry);
    }

    private void RefreshStartupRegistration()
    {
        if (!_config.StartWithWindows)
        {
            return;
        }

        try
        {
            StartupManager.SetEnabled(true);
        }
        catch (Exception ex) when (
            ex is UnauthorizedAccessException or
            System.Security.SecurityException or
            InvalidOperationException)
        {
            AppLogger.Write($"Could not refresh startup registration: {ex.Message}");
        }
    }

    private void SetStatus(string text)
    {
        if (_statusMenuItem.Owner?.InvokeRequired == true)
        {
            _statusMenuItem.Owner.BeginInvoke(() => _statusMenuItem.Text = text);
            return;
        }

        _statusMenuItem.Text = text;
    }

    private void SetTrayText(string text)
    {
        _notifyIcon.Text = text.Length <= 63 ? text : text[..63];
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _shutdownCancellation.Cancel();
        _updateLoopCancellation?.Cancel();
        _activationRegistration?.Unregister(null);
        _settingsForm?.Close();
        _notifyIcon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _isExiting = true;
            _shutdownCancellation.Cancel();
            _updateLoopCancellation?.Cancel();
            _activationRegistration?.Unregister(null);
            _startupTimer.Dispose();
            _notifyIcon.Dispose();
            _updater.Dispose();
        }

        base.Dispose(disposing);
    }

    private enum UpdateSource
    {
        Automatic,
        TrayManual
    }

    private static string GetSourceName(UpdateSource source) =>
        source == UpdateSource.Automatic
            ? "自动更新"
            : "托盘手动更新 DNS";

    private static string GetOutcomeText(ProtocolUpdateResult result) =>
        result.Outcome switch
        {
            UpdateOutcome.Success => "成功",
            UpdateOutcome.Failure => "失败",
            _ => "未更新"
        };
}
