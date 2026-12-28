using System.Threading;
using Network;

// The Mac side of app/NetworkCost.cs: what NWPathMonitor says about the connection in use.
static partial class NetworkCost
{
    const int PathMs = 2000;

    public static bool Metered()
    {
        bool sparingly = false;
        using (var told = new ManualResetEventSlim())
        using (var monitor = new NWPathMonitor())
        {
            monitor.SnapshotHandler = path =>
            {
                sparingly = path.IsExpensive || path.IsConstrained;
                told.Set();
            };
            monitor.SetQueue(CoreFoundation.DispatchQueue.GetGlobalQueue(CoreFoundation.DispatchQueuePriority.Background));
            monitor.Start();
            told.Wait(PathMs);
            monitor.Cancel();
        }
        return sparingly;
    }
}
