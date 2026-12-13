namespace FourFoldAccountManager.Core.Data;

// Built-in plugins enqueue immutable snapshots from the UI thread. Keep writes in order without
// waiting for a disk flush on every battle, and finish the last save before the app exits.
internal sealed class PluginSnapshotWriter(string path) : IDisposable
{
    private Task _write = Task.CompletedTask;
    private volatile bool _failed;

    public bool Failed => _failed;

    public void Save<T>(T snapshot)
    {
        var previous = _write;
        _write = Task.Run(async () =>
        {
            await previous;
            try
            {
                await AtomicJsonFile.WriteAsync(path, snapshot, CancellationToken.None);
                _failed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _failed = true;
            }
        });
    }

    public void Dispose() => _write.GetAwaiter().GetResult();
}
