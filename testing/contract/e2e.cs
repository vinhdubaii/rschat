using System.Collections.Concurrent;
using rschat;

static class E2e
{
    public static async Task<int> Run(string dir)
    {
        var fails = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) fails++; }
        var host = Path.GetFullPath("fakehost.py");
        // A zip or a git checkout on some setups drops the executable bit, and HostClient starts
        // the host directly, so make sure the stand-in can be launched.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(host, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // Sockets left behind by earlier runs would make the cleanup check below meaningless.
    foreach (var stale in Directory.GetFiles(Path.GetTempPath(), "CoreFxPipe_rschat-*"))
        File.Delete(stale);

    // 1. happy path: launch, handshake, request/response, clean shutdown
        {
            Environment.SetEnvironmentVariable("FAKE_MODE", "ok");
            var got = new ConcurrentQueue<HostMsg>();
            string? down = null;
            var c = new HostClient();
            c.Msg += got.Enqueue; c.Down += w => down = w;
            await c.StartAsync(host, Path.Combine(dir, "data"));
            await Task.Delay(500);
            Check(got.OfType<ReadyMsg>().Any(r => r.Name == Path.Combine(dir, "data") && r.Protocol == 1), "ready received; --data-dir and --endpoint reached the host, token accepted");
            Check(got.OfType<QrMsg>().Any(), "qr received");
            await c.SendAsync(new Cmd.Ping());
            await c.SendAsync(new Cmd.SendMessage("t9", "chào", true));
            await Task.Delay(500);
            Check(got.OfType<PongMsg>().Any(), "pong after ping");
            Check(got.OfType<MessageSentMsg>().Any(m => m.ThreadId == "t9" && m.Text == "chào"), "message_sent echoes UTF-8 text");
            await c.DisposeAsync();
            await Task.Delay(300);
            Check(down == null, "no Down event on a deliberate shutdown");
            Check(Directory.GetFiles(Path.GetTempPath(), "CoreFxPipe_rschat-*").Length == 0, "host removed its socket (clean exit on shutdown)");
        }

        // 2. host dies before creating the pipe: StartAsync fails fast with the exit code and stderr
        {
            Environment.SetEnvironmentVariable("FAKE_MODE", "die");
            var c = new HostClient();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string? err = null;
            try { await c.StartAsync(host, Path.Combine(dir, "data")); } catch (Exception e) { err = e.Message; }
            Check(err != null && err.Contains("7") && err.Contains("boom"), "early host death reported with exit code and stderr: " + err?.Replace("\n", " | "));
            Check(sw.Elapsed < TimeSpan.FromSeconds(8), $"…and quickly ({sw.ElapsedMilliseconds} ms, not the 15 s connect timeout)");
            await c.DisposeAsync();
        }

        // 3. host crashes after ready: exactly one Down event
        {
            Environment.SetEnvironmentVariable("FAKE_MODE", "die_after_ready");
            var downs = new ConcurrentQueue<string>();
            var c = new HostClient();
            c.Down += downs.Enqueue;
            await c.StartAsync(host, Path.Combine(dir, "data"));
            await Task.Delay(1500);
            Check(downs.Count == 1, $"one Down event after a crash (got {downs.Count}): " + downs.FirstOrDefault()?.Replace("\n", " | "));
            await c.DisposeAsync();
        }

        // 4. wrong host executable
        {
            var c = new HostClient();
            string? err = null;
            try { await c.StartAsync(Path.Combine(dir, "nope.exe"), Path.Combine(dir, "data")); } catch (Exception e) { err = e.Message; }
            Check(err == Str.HostMissing, "missing rschat_host.exe gives the friendly message");
        }

        Console.WriteLine(fails == 0 ? "e2e: ok" : $"e2e: {fails} FAILED");
        return fails == 0 ? 0 : 1;
    }
}
