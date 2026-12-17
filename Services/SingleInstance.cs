using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace Claudio.Services;

/// <summary>
/// Keeps one CLAUDIO per Windows session. A second launch passes its files to the
/// running copy over a named pipe (current user only) and exits.
/// </summary>
public static class SingleInstance
{
    // Stable per user (string.GetHashCode differs between processes).
    static readonly string Id = "CLAUDIO-" + Convert.ToHexString(
        System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(Environment.UserDomainName + "\\" + Environment.UserName + AppPaths.Profile)))[..12];
    static readonly string PipeName = Id + "-open";
    static Mutex? mutex;
    static CancellationTokenSource? serverCts;

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);
    const int ASFW_ANY = -1;

    /// <summary>True if this is the first copy. Keep the result for the app's lifetime.</summary>
    public static bool TryClaim()
    {
        mutex = new Mutex(true, @"Local\" + Id, out bool created);
        if (!created) { mutex.Dispose(); mutex = null; }
        return created;
    }

    /// <summary>Sends the paths to the running copy. Returns false if it couldn't be reached.</summary>
    public static bool SendToRunning(IEnumerable<string> args)
    {
        var paths = args.Select(a => { try { return Path.GetFullPath(a); } catch { return a; } }).ToList();
        AllowSetForegroundWindow(ASFW_ANY); // let the running copy come to the front
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                client.Connect(500);
                using var writer = new StreamWriter(client, new UTF8Encoding(false));
                foreach (var p in paths) writer.WriteLine(p);
                writer.Flush();
                return true;
            }
            catch (Exception) when (attempt < 9)
            {
                Thread.Sleep(300); // the first copy may still be starting up
            }
            catch (Exception) { }
        }
        return false;
    }

    /// <summary>Listens for other launches; <paramref name="onOpen"/> runs on a background thread.</summary>
    public static void StartServer(Action<string[]> onOpen)
    {
        serverCts = new CancellationTokenSource();
        var token = serverCts.Token;
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var lines = new List<string>();
                    string? line;
                    while ((line = await reader.ReadLineAsync(token)) != null)
                        if (line.Length > 0) lines.Add(line);
                    onOpen(lines.ToArray());
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { App.Log(ex); await Task.Delay(200); }
            }
        });
    }

    public static void Stop()
    {
        serverCts?.Cancel();
        try { mutex?.ReleaseMutex(); } catch { }
        mutex?.Dispose();
        mutex = null;
    }
}
