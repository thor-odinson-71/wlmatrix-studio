namespace MatrixStudio.Core;

/// <summary>User-local instance lock and reopen request. No listener or network port.</summary>
public sealed class StudioInstanceGate : IDisposable
{
    private readonly FileStream _lock;
    private readonly string _request;
    private StudioInstanceGate(FileStream stream, string request) { _lock = stream; _request = request; }

    public static string DefaultDirectory => Path.Combine(StudioPaths.Home, ".cache", "matrix-studio", "session");
    private static string RequestPath(string directory) => Path.Combine(directory, "show.request");

    public static StudioInstanceGate? TryAcquire(string directory)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            var stream = new FileStream(Path.Combine(directory, "studio.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            return new(stream, RequestPath(directory));
        }
        catch (IOException) { return null; }
    }

    public static void RequestShow(string directory)
    {
        string temp = Path.Combine(directory, ".show-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.WriteAllText(temp, "show");
            File.Move(temp, RequestPath(directory), true);
        }
        finally { File.Delete(temp); }
    }

    public bool ConsumeShowRequest()
    {
        if (!File.Exists(_request)) return false;
        File.Delete(_request);
        return true;
    }

    public void Dispose() => _lock.Dispose();
}
