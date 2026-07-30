using System.Threading;

namespace DuckDNSClient;

internal sealed class SingleInstanceCoordinator : IDisposable
{
    private const string DefaultInstanceId = "96E053AC-C0BE-43EA-A077-8819EF090D37";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showSettingsEvent;
    private bool _disposed;

    public bool IsPrimaryInstance { get; }

    public WaitHandle ShowSettingsWaitHandle => _showSettingsEvent;

    public SingleInstanceCoordinator(string instanceId = DefaultInstanceId)
    {
        _showSettingsEvent = new EventWaitHandle(
            false,
            EventResetMode.AutoReset,
            $@"Local\DuckDNSClient_ShowSettings_{instanceId}");

        _mutex = new Mutex(
            true,
            $@"Local\DuckDNSClient_{instanceId}",
            out var isPrimaryInstance);
        IsPrimaryInstance = isPrimaryInstance;
    }

    public void SignalPrimaryInstance() => _showSettingsEvent.Set();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (IsPrimaryInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The operating system will still release the handle below.
            }
        }

        _mutex.Dispose();
        _showSettingsEvent.Dispose();
    }
}
