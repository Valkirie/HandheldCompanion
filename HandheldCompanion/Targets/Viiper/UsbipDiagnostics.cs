using HandheldCompanion.Shared;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HandheldCompanion.Targets.Viiper;

internal static class UsbipDiagnostics
{
    private static readonly object Sync = new();
    private static bool running;
    private static int pending;
    private static string lastReason = string.Empty;
    private static Task worker = Task.CompletedTask;

    public static Task RequestSnapshot(string reason)
    {
        lock (Sync)
        {
            pending++;
            lastReason = reason;
            if (!running)
            {
                running = true;
                worker = Task.Run(CaptureLoopAsync);
            }
            return worker;
        }
    }

    private static async Task CaptureLoopAsync()
    {
        while (true)
        {
            // ponytail: one serialized snapshot per burst, at most once per second; use driver enumeration if CLI capture becomes costly.
            await Task.Delay(1000).ConfigureAwait(false);
            string reason;
            int requests;
            lock (Sync)
            {
                reason = lastReason;
                requests = pending;
                pending = 0;
            }

            LogManager.LogInformation("USBIP import snapshot requested: lastReason={0}, coalescedRequests={1}", reason, requests);
            await CaptureAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBip", "usbip.exe")).ConfigureAwait(false);

            lock (Sync)
            {
                if (pending == 0)
                {
                    running = false;
                    return;
                }
            }
        }
    }

    internal static async Task CaptureAsync(string executable)
    {
        try
        {
            if (!File.Exists(executable))
            {
                LogManager.LogInformation("USBIP import snapshot unavailable: diagnostic utility not found at {0}; no device changes made", executable);
                return;
            }

            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(executable)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add("port");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            process.Start();
            try
            {
                Task<string> output = ReadOutputAsync(process.StandardOutput, timeout.Token);
                Task<string> error = ReadOutputAsync(process.StandardError, timeout.Token);
                await Task.WhenAll(output, error, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
                LogManager.LogInformation("USBIP import snapshot: exitCode={0}, stdout={1}, stderr={2}", process.ExitCode,
                    string.IsNullOrWhiteSpace(output.Result) ? "<empty>" : output.Result,
                    string.IsNullOrWhiteSpace(error.Result) ? "<empty>" : error.Result);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    if (!process.WaitForExit(1000))
                        LogManager.LogWarning("USBIP diagnostic utility did not exit after termination");
                }
            }
        }
        catch (OperationCanceledException)
        {
            LogManager.LogWarning("USBIP import snapshot timed out after 3 seconds; no device changes made");
        }
        catch (Exception ex)
        {
            LogManager.LogWarning("USBIP import snapshot failed: {0}", ex.Message);
        }
    }

    private static async Task<string> ReadOutputAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        const int limit = 16384;
        var output = new StringBuilder();
        var buffer = new char[1024];
        bool truncated = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
        {
            int keep = Math.Min(read, limit - output.Length);
            output.Append(buffer, 0, keep);
            truncated |= keep < read;
        }
        if (truncated)
            output.Append(" <truncated>");
        return output.ToString();
    }
}
