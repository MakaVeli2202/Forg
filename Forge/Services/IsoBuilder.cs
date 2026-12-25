using System.Diagnostics;
using System.IO;

namespace Forge.Services;

internal sealed record IsoSourceFile(string RelativePath, long Length, DateTime Modified);
internal sealed record IsoBuildPlan(string Source, string Output, IReadOnlyList<IsoSourceFile> Files, long Bytes);
internal sealed record IsoBuildProgress(string Stage, double? Percent = null);

internal static class IsoBuilder
{
    private static readonly string[] Required =
    [
        "setup.exe", "sources/boot.wim", "boot/etfsboot.com", "efi/microsoft/boot/efisys.bin"
    ];

    internal static IsoBuildPlan Plan(string source, string output, CancellationToken token = default)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        output = Path.GetFullPath(output);
        if (!Path.GetExtension(output).Equals(".iso", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a destination ending in .iso.");

        string parent = Path.GetDirectoryName(output) ?? throw new InvalidDataException("Choose a destination folder.");
        RequireLocal(source, allowOptical: true);
        RequireLocal(parent, allowOptical: false);
        CheckDirectories(source);
        CheckDirectories(parent);
        string relation = Path.GetRelativePath(source, output);
        if (!Path.IsPathRooted(relation) &&
            !relation.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Choose an output outside the installation media folder.");
        CheckAvailableOutput(output);

        var files = new List<IsoSourceFile>();
        var pending = new Stack<string>();
        pending.Push(source);
        long bytes = 0;
        while (pending.TryPop(out string? path))
        {
            token.ThrowIfCancellationRequested();
            RejectReparse(File.GetAttributes(path));
            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
            {
                token.ThrowIfCancellationRequested();
                var attributes = File.GetAttributes(entry);
                RejectReparse(attributes);
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    pending.Push(entry);
                    continue;
                }

                var file = new FileInfo(entry);
                files.Add(new IsoSourceFile(Path.GetRelativePath(source, entry), file.Length, file.LastWriteTimeUtc));
                bytes = checked(bytes + file.Length);
                if (files.Count > 100_000) throw new InvalidDataException("The source has too many files.");
            }
        }

        var present = files.Where(file => file.Length > 0)
            .Select(file => file.RelativePath.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string expected in Required)
            if (!present.Contains(expected))
                throw new InvalidDataException($"The Windows setup folder is missing {expected}.");
        if (!present.Contains("sources/install.wim") && !present.Contains("sources/install.esd") &&
            !present.Contains("sources/install.swm"))
            throw new InvalidDataException("The source needs a nonempty install.wim, install.esd, or install.swm.");
        return new IsoBuildPlan(source, output, files.AsReadOnly(), bytes);
    }

    internal static async Task<string> BuildAsync(IsoBuildPlan plan, string tool,
        IProgress<IsoBuildProgress> progress, CancellationToken token,
        Func<ProcessStartInfo, IProgress<IsoBuildProgress>, CancellationToken, Task>? run = null)
    {
        token.ThrowIfCancellationRequested();
        string parent = Path.GetDirectoryName(plan.Output)!;
        CheckDirectories(parent);
        CheckAvailableOutput(plan.Output);
        // Reserve space for the source snapshot and the new image on the same volume.
        long required = checked(plan.Bytes * 2 + 128L * 1024 * 1024);
        if (new DriveInfo(Path.GetPathRoot(parent)!).AvailableFreeSpace < required)
            throw new IOException("The destination needs room for a temporary source copy and the ISO.");

        var stage = Directory.CreateDirectory(Path.Combine(parent, $".forge-iso-{Guid.NewGuid():N}"));
        string partial = Path.Combine(stage.FullName, "image.iso");
        try
        {
            string media = Directory.CreateDirectory(Path.Combine(stage.FullName, "media")).FullName;
            long copied = 0;
            double lastPercent = -1;
            byte[] buffer = new byte[1024 * 1024];
            foreach (var file in plan.Files)
            {
                token.ThrowIfCancellationRequested();
                string source = Path.Combine(plan.Source, file.RelativePath);
                string target = Path.Combine(media, file.RelativePath);
                CheckDirectories(Path.GetDirectoryName(source)!);
                RejectReparse(File.GetAttributes(source));
                await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
                    buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan);
                if (input.Length != file.Length || File.GetLastWriteTimeUtc(source) != file.Modified)
                    throw new IOException("The installation source changed after review. Review it again.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, buffer.Length, FileOptions.Asynchronous);
                int read;
                while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    copied += read;
                    double percent = (int)(100d * copied / plan.Bytes);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress.Report(new IsoBuildProgress("Copying installation media", percent));
                    }
                }
            }

            // Put boot files first, as Microsoft requires for large images.
            string[] priorities = ["boot/bcd", "boot/boot.sdi", "boot/bootfix.bin", "boot/etfsboot.com",
                "bootmgr", "bootmgr.efi", "efi/microsoft/boot/bcd", "efi/microsoft/boot/efisys.bin",
                "sources/boot.wim"];
            var staged = plan.Files.Select(file => file.RelativePath.Replace('\\', '/'))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            // These known filenames use only ASCII, a subset of the Windows ANSI code pages.
            string order = string.Join("\r\n", priorities.Where(staged.Contains)
                .Select(path => path.Replace('/', '\\'))) + "\r\n";
            await File.WriteAllTextAsync(Path.Combine(stage.FullName, "boot-order.txt"), order,
                System.Text.Encoding.ASCII, token).ConfigureAwait(false);

            progress.Report(new IsoBuildProgress("Building the ISO with Windows ADK"));
            await (run ?? RunToolAsync)(Command(tool, stage.FullName), progress, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            await using var image = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read,
                buffer.Length, FileOptions.Asynchronous);
            RejectReparse(File.GetAttributes(partial));
            if (!HasBootRecord(image))
                throw new InvalidDataException("The authoring tool did not produce an image with a boot record.");

            image.Position = 0;
            progress.Report(new IsoBuildProgress("Calculating SHA-256", 0));
            string digest = await IsoVerifier.HashAsync(image,
                new HashProgress(progress), token).ConfigureAwait(false);
            await image.DisposeAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            CheckDirectories(parent);
            File.Move(partial, plan.Output, overwrite: false);
            return digest;
        }
        finally
        {
            // This directory was created exclusively for this build beside the destination.
            try { stage.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                progress.Report(new IsoBuildProgress($"Temporary files remain in {stage.FullName}"));
            }
        }
    }

    internal static ProcessStartInfo Command(string tool, string stage)
    {
        if (!Path.IsPathFullyQualified(tool)) throw new ArgumentException("An absolute tool path is required.");
        return new ProcessStartInfo
        {
            FileName = tool,
            WorkingDirectory = stage,
            ArgumentList = { "-m", "-o", "-u2", "-udfver102", "-lFORGE_WIN", "-yoboot-order.txt",
                "-bootdata:2#p0,e,bmedia\\boot\\etfsboot.com#pEF,e,bmedia\\efi\\microsoft\\boot\\efisys.bin",
                "media", "image.iso" },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
    }

    private static bool HasBootRecord(Stream image)
    {
        const int sectorSize = 2048;
        Span<byte> descriptor = stackalloc byte[75];
        for (int sector = 16; sector < 64 && image.Length >= (sector + 1L) * sectorSize; sector++)
        {
            image.Position = sector * sectorSize;
            image.ReadExactly(descriptor);
            if (descriptor[0] == 0 && descriptor[1..6].SequenceEqual("CD001"u8)
                && descriptor[7..30].SequenceEqual("EL TORITO SPECIFICATION"u8))
            {
                // El Torito stores the catalog LBA after two 32-byte identifiers.
                uint catalog = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(descriptor[71..]);
                if (catalog < 16 || (catalog + 1L) * sectorSize > image.Length) return false;
                image.Position = catalog * (long)sectorSize;
                Span<byte> entries = stackalloc byte[sectorSize];
                image.ReadExactly(entries);
                if (entries[0] != 1 || entries[1] != 0 || entries[30] != 0x55 || entries[31] != 0xaa ||
                    entries[32] != 0x88) return false;

                for (int offset = 64; offset + 32 < entries.Length && entries[offset] is 0x90 or 0x91;)
                {
                    int count = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(entries[(offset + 2)..]);
                    int sectionEnd = offset + 32 + 32 * count;
                    if (sectionEnd > entries.Length) return false;
                    if (entries[offset + 1] == 0xef)
                        for (int entry = offset + 32; entry < sectionEnd; entry += 32)
                            if (entries[entry] == 0x88) return true;
                    if (entries[offset] == 0x91) break;
                    offset = sectionEnd;
                }
                return false;
            }
        }
        return false;
    }

    private static async Task RunToolAsync(ProcessStartInfo start, IProgress<IsoBuildProgress> progress,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException("Could not start Oscdimg.");
        var standard = DrainAsync(process.StandardOutput, progress);
        var errors = DrainAsync(process.StandardError, progress);
        try { await process.WaitForExitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            // This subprocess only writes the private staging image.
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) when (process.HasExited) { }
                catch (System.ComponentModel.Win32Exception)
                {
                    progress.Report(new IsoBuildProgress("Waiting for the image tool to exit before cleaning up"));
                }
            }
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(standard, errors).ConfigureAwait(false);
            throw;
        }
        await Task.WhenAll(standard, errors).ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Oscdimg exited with code {process.ExitCode}.");
        token.ThrowIfCancellationRequested();
    }

    private static async Task DrainAsync(StreamReader reader, IProgress<IsoBuildProgress> progress)
    {
        string? line;
        while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
        {
            var match = System.Text.RegularExpressions.Regex.Match(line, @"(?<![0-9])([0-9]{1,3})%");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int value))
                progress.Report(new IsoBuildProgress("Building the ISO with Windows ADK", Math.Min(value, 100)));
            else if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                progress.Report(new IsoBuildProgress(line.Length > 180 ? line[..180] : line));
        }
    }

    private static void CheckDirectories(string path)
    {
        for (DirectoryInfo? dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
        {
            if (!dir.Exists) throw new DirectoryNotFoundException("Choose an existing accessible folder.");
            RejectReparse(dir.Attributes);
        }
    }

    private static void CheckAvailableOutput(string output)
    {
        if (Path.Exists(output)) throw new IOException("The output already exists. Choose a new filename.");
    }

    private static void RequireLocal(string path, bool allowOptical)
    {
        string root = Path.GetPathRoot(path)!;
        if (OperatingSystem.IsWindows() && (root.StartsWith(@"\\", StringComparison.Ordinal) || root.Length != 3))
            throw new InvalidDataException("Choose a local drive path.");
        DriveType type = new DriveInfo(root).DriveType;
        if (type != DriveType.Fixed && !(allowOptical && type == DriveType.CDRom))
            throw new InvalidDataException(allowOptical ? "Choose a local folder or mounted Windows ISO."
                : "Choose an output folder on a fixed local drive.");
    }

    private static void RejectReparse(FileAttributes attributes)
    {
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Linked files, junctions, and online placeholders are not supported.");
    }

    private sealed class HashProgress(IProgress<IsoBuildProgress> progress) : IProgress<int>
    {
        public void Report(int value) => progress.Report(new IsoBuildProgress("Calculating SHA-256", value));
    }
}
