namespace DuckDNSClient;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instanceCoordinator = new SingleInstanceCoordinator();
        if (!instanceCoordinator.IsPrimaryInstance)
        {
            instanceCoordinator.SignalPrimaryInstance();
            return;
        }

        ApplicationConfiguration.Initialize();
        using var applicationContext = new TrayApplicationContext(
            instanceCoordinator.ShowSettingsWaitHandle);
        Application.Run(applicationContext);
    }
}
