using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace rschat;

/// Owns the rschat_host child process and the private named pipe to it.
///
/// The endpoint name and the token are random per launch. The token travels in the child's
/// environment (never on its command line, where other processes could read it) and is proven
/// to the host in the first line sent over the pipe.
public sealed class HostClient : IAsyncDisposable
{
    public const int Protocol = 1;

    static readonly JsonSerializerOptions json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    readonly ConcurrentQueue<string> errlines = new();
    readonly SemaphoreSlim wlock = new(1, 1);
    Process? proc;
    NamedPipeClientStream? pipe;
    StreamWriter? wr;
    bool closed;
    int downed;

    /// Raised on a background thread for every message from the host.
    public event Action<HostMsg>? Msg;

    /// Raised once when the host or the pipe goes away, with a reason fit for the user.
    public event Action<string>? Down;

    public async Task StartAsync(string hostExe, string dataDir, CancellationToken ct = default)
    {
        if (!File.Exists(hostExe))
            throw new FileNotFoundException(Str.HostMissing);

        var endpoint = "rschat-" + Guid.NewGuid().ToString("N");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        var psi = new ProcessStartInfo(hostExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("--endpoint=" + endpoint);
        psi.ArgumentList.Add("--data-dir=" + dataDir);
        psi.Environment["RSCHAT_HOST_TOKEN"] = token;

        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.ErrorDataReceived += (_, e) => Keep(e.Data);
        p.OutputDataReceived += (_, e) => Keep(e.Data);
        p.Exited += (_, _) =>
        {
            // With redirected output the last stderr lines can arrive after Exited; the
            // parameterless WaitForExit waits for them, so the reason below is complete.
            try { p.WaitForExit(); }
            catch (InvalidOperationException) { }
            exited.TrySetResult();
            RaiseDown(string.Format(Str.HostExited, SafeExitCode(p)) + Tail());
        };
        proc = p;
        p.Start();
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();

        // CurrentUserOnly also makes the client refuse a pipe owned by another user.
        var pc = new NamedPipeClientStream(".", endpoint, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        pipe = pc;

        // The host creates the pipe only after it has opened its data folder, so wait for it, but
        // stop at once if the process dies instead of sitting out the whole timeout.
        var connect = pc.ConnectAsync(15000, ct);
        if (await Task.WhenAny(connect, exited.Task) == exited.Task)
            throw new IOException(string.Format(Str.HostExited, SafeExitCode(p)) + Tail());
        await connect;

        var utf8 = new UTF8Encoding(false);
        wr = new StreamWriter(pc, utf8) { NewLine = "\n" };
        await SendAsync(new Cmd.Hello(token, Protocol));
        _ = Task.Run(() => ReadLoop(new StreamReader(pc, utf8)));
    }

    /// One command as its NDJSON line (without the newline); also used by the contract test.
    internal static string Encode(object cmd) => JsonSerializer.Serialize(cmd, cmd.GetType(), json);

    /// Parses one host line; internal for the same reason.
    internal static HostMsg? Decode(string line) => HostMsg.Parse(line, json);

    public async Task SendAsync(object cmd)
    {
        var w = wr ?? throw new InvalidOperationException("not connected");
        var line = Encode(cmd);
        await wlock.WaitAsync();
        try
        {
            await w.WriteLineAsync(line);
            await w.FlushAsync();
        }
        finally
        {
            wlock.Release();
        }
    }

    async Task ReadLoop(StreamReader rd)
    {
        try
        {
            string? line;
            while ((line = await rd.ReadLineAsync()) != null)
            {
                var m = Decode(line);
                if (m != null)
                    Msg?.Invoke(m);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The pipe closed under us: reported below like a normal end of stream.
        }
        RaiseDown(Str.HostClosed + Tail());
    }

    void RaiseDown(string why)
    {
        if (closed || Interlocked.Exchange(ref downed, 1) == 1)
            return;
        Down?.Invoke(why);
    }

    void Keep(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        errlines.Enqueue(line);
        while (errlines.Count > 8 && errlines.TryDequeue(out _)) { }
    }

    string Tail() => errlines.IsEmpty ? "" : "\n" + string.Join("\n", errlines);

    static int SafeExitCode(Process p)
    {
        try { return p.ExitCode; }
        catch (InvalidOperationException) { return -1; }
    }

    public async ValueTask DisposeAsync()
    {
        if (closed)
            return;
        closed = true;

        try
        {
            if (pipe is { IsConnected: true })
                await SendAsync(new Cmd.Shutdown()).WaitAsync(TimeSpan.FromSeconds(1));
        }
        catch (Exception) { /* best effort: we kill the process below if it lingers */ }

        try { pipe?.Dispose(); } catch (Exception) { }

        if (proc != null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try { await proc.WaitForExitAsync(cts.Token); }
                    catch (OperationCanceledException) { proc.Kill(true); }
                }
            }
            catch (InvalidOperationException) { }
            proc.Dispose();
        }
    }
}
