namespace DuckDNSClient;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private readonly WaitHandle _showSettingsWaitHandle;
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusMenuItem;
    private readonly DuckDnsUpdater _updater = new();
    private readonly CancellationTokenSource _shutdownCancellation = new();
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private readonly System.Windows.Forms.Timer _startupTimer = new() { Interval = 1 };
    private RegisteredWaitHandle? _activationRegistration;
    private CancellationTokenSource? _updateLoopCancellation;
    private SynchronizationContext? _uiContext;
    private SettingsForm? _settingsForm;
    private UpdateResult? _lastUpdateResult;
    private AppConfig _config;
    private DateTimeOffset? _lastSuccessAt;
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

        var updateNowMenuItem = new ToolStripMenuItem("立即更新");
        updateNowMenuItem.Click += async (_, _) => await UpdateNowAsync();

        var settingsMenuItem = new ToolStripMenuItem("设置…");
        settingsMenuItem.Click += (_, _) => ShowSettings();

        var exitMenuItem = new ToolStripMenuItem("退出");
        exitMenuItem.Click += (_, _) => ExitApplication();

        var contextMenu = new ContextMenuStrip();
        contextMenu.Items.AddRange(
        [
            _statusMenuItem,
            new ToolStripSeparator(),
            updateNowMenuItem,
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
        _notifyIcon.DoubleClick += (_, _) => ShowSettings();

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

        // Every interactive launch opens settings while also keeping the tray icon active.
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
            await UpdateNowAsync();
            using var timer = new PeriodicTimer(updateInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await UpdateNowAsync();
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

    private async Task UpdateNowAsync()
    {
        if (_isExiting || !await _updateLock.WaitAsync(0))
        {
            return;
        }

        try
        {
            if (!_config.IsComplete)
            {
                SetStatus("状态：尚未配置");
                return;
            }

            SetStatus("状态：正在更新 IPv4 / IPv6…");
            var result = await _updater.UpdateAsync(_config, _shutdownCancellation.Token);
            if (_isExiting)
            {
                return;
            }

            _lastUpdateResult = result;
            ApplyUpdateResultToTray(result);
        }
        catch (OperationCanceledException) when (_shutdownCancellation.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        finally
        {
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
            UpdateFromSettingsAsync);
        _settingsForm = settingsForm;

        try
        {
            if (settingsForm.ShowDialog() == DialogResult.OK &&
                settingsForm.SavedConfig is not null)
            {
                _config = settingsForm.SavedConfig;
                RestartUpdateLoop();
            }
        }
        finally
        {
            _settingsForm = null;
            settingsForm.Dispose();
        }
    }

    private async Task<UpdateResult> UpdateFromSettingsAsync(AppConfig config)
    {
        await _updateLock.WaitAsync(_shutdownCancellation.Token);
        try
        {
            var result = await _updater.UpdateAsync(config, _shutdownCancellation.Token);
            _lastUpdateResult = result;
            ApplyUpdateResultToTray(result);
            return result;
        }
        finally
        {
            _updateLock.Release();
        }
    }

    private void ApplyUpdateResultToTray(UpdateResult result)
    {
        if (result.IsSuccess)
        {
            _lastSuccessAt = DateTimeOffset.Now;
            SetStatus($"状态：{result.Message} {_lastSuccessAt:HH:mm:ss}");
            SetTrayText($"DuckDNS：{result.Message}（{_lastSuccessAt:HH:mm:ss}）");
            return;
        }

        var lastSuccess = _lastSuccessAt is null
            ? string.Empty
            : $"；上次成功 {_lastSuccessAt:HH:mm:ss}";
        SetStatus($"状态：更新失败：{result.Message}{lastSuccess}");
        SetTrayText($"DuckDNS：更新失败：{result.Message}");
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
}
