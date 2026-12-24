using System.Diagnostics;
using System.IO;

namespace Forge.Services;

internal static class ProcessRunner
{
    internal static async Task<string> ExecuteAsync(ProcessStartInfo start, TimeSpan? timeout = null)
    {
        using var process = Process.Start(start) ?? throw new IOException("Unable to start process.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        var drain = Task.WhenAll(process.WaitForExitAsync(), output, errors);
        try { await drain.WaitAsync(timeout ?? TimeSpan.FromMinutes(30)); }
        catch (TimeoutException)
        {
            // Installer transactions may continue. Never terminate the process tree mid-write.
            throw new TimeoutException("Timed out. Check operation status before retrying.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Command failed (exit {process.ExitCode}).");
        return await output;
    }
}
