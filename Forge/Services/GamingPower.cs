using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Forge.Services;

internal sealed record GamingProfile(string Id, string Name, Guid Scheme, string Tradeoff);
internal sealed record PowerChange(Guid Original, Guid Target);

internal sealed class GamingPower(string journal, Func<string[], Task<string>> execute)
{
    internal static readonly IReadOnlyList<GamingProfile> Profiles = Array.AsReadOnly(new[]
    {
        new GamingProfile("balanced", "Balanced", Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e"),
            "Lets Windows balance responsiveness and energy use."),
        new GamingProfile("performance", "High performance", Guid.Parse("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"),
            "May increase power use, heat and fan noise. Measure the effect in your own game."),
        new GamingProfile("saver", "Power saver", Guid.Parse("a1841308-3541-4fab-bc81-f71556f20b4a"),
            "Can extend battery life and reduce peak performance.")
    });
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 3
    };
    private sealed record ProfileFile(int Version, string Profile);
    private static readonly Regex SchemeId = new(@"\b[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\b");

    internal static async Task<string> RunPowerCfgAsync(string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        return await ProcessRunner.ExecuteAsync(start, TimeSpan.FromSeconds(12)).ConfigureAwait(false);
    }

    internal async Task<Guid> ActiveAsync()
    {
        var match = SchemeId.Match(await execute(["/getactivescheme"]).ConfigureAwait(false));
        return match.Success ? Guid.Parse(match.Value) : throw new InvalidDataException("Windows did not return an active power plan.");
    }

    internal async Task<PowerChange> PreviewAsync(GamingProfile profile)
    {
        if (!Profiles.Contains(profile)) throw new InvalidDataException("Unknown Forge profile.");
        string list = await execute(["/list"]).ConfigureAwait(false);
        if (!SchemeId.Matches(list).Any(match => Guid.Parse(match.Value) == profile.Scheme))
            throw new InvalidOperationException("This Windows installation does not offer the selected plan.");
        return new PowerChange(await ActiveAsync().ConfigureAwait(false), profile.Scheme);
    }

    internal PowerChange? Pending()
    {
        if (!Path.Exists(journal)) return null;
        using var file = OpenSmall(journal);
        var result = JsonSerializer.Deserialize<PowerChange>(file, Json);
        return result is { Original: var original, Target: var target } && original != Guid.Empty &&
            original != target && Profiles.Any(p => p.Scheme == target)
            ? result : throw new InvalidDataException("Forge's local rollback record could not be read.");
    }

    internal async Task ApplyAsync(PowerChange plan)
    {
        using var gate = LockJournal();
        if (Pending() != null)
            throw new InvalidOperationException("Restore the previous Forge power change before applying another.");
        if (!Profiles.Any(p => p.Scheme == plan.Target) || plan.Original == Guid.Empty)
            throw new InvalidDataException("Unexpected power plan.");
        if (await ActiveAsync().ConfigureAwait(false) != plan.Original)
            throw new InvalidOperationException("The active power plan changed after review. Preview it again.");
        if (plan.Target == plan.Original) return;
        using (var stream = new FileStream(journal, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                   4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(stream, plan, Json);
            stream.Flush(flushToDisk: true);
        }
        await ChangeAsync(plan.Target).ConfigureAwait(false);
    }

    internal async Task RestoreAsync(PowerChange reviewed)
    {
        using var gate = LockJournal();
        var pending = Pending() ?? throw new InvalidOperationException("There is no recorded Forge power change.");
        if (reviewed != pending) throw new InvalidOperationException("The rollback record changed after review.");
        Guid active = await ActiveAsync().ConfigureAwait(false);
        if (active != pending.Original)
        {
            if (active != pending.Target)
                throw new InvalidOperationException("Someone changed the power plan separately. Review it in Windows Power Options.");
            await ChangeAsync(pending.Original).ConfigureAwait(false);
        }
        File.Delete(journal);
    }

    private async Task ChangeAsync(Guid plan)
    {
        await execute(["/setactive", plan.ToString("D")]).ConfigureAwait(false);
        if (await ActiveAsync().ConfigureAwait(false) != plan)
            throw new InvalidOperationException("Windows did not report the expected active power plan. The recovery record is retained.");
    }

    private FileStream LockJournal()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(journal)!);
        return new FileStream(journal + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal static GamingProfile Import(string path)
    {
        using var stream = OpenSmall(path);
        var file = JsonSerializer.Deserialize<ProfileFile>(stream, Json);
        if (file is not { Version: 1 }) throw new InvalidDataException("Unsupported Forge power profile.");
        return Profiles.SingleOrDefault(profile => profile.Id == file.Profile) ??
            throw new InvalidDataException("The file does not name a supported Forge power profile.");
    }

    internal static void Export(string path, GamingProfile profile)
    {
        if (!Profiles.Contains(profile)) throw new InvalidDataException("Unknown profile.");
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, new ProfileFile(1, profile.Id), Json);
    }

    private static FileStream OpenSmall(string path)
    {
        var stream = File.OpenRead(path);
        if (stream.Length <= 4096) return stream;
        stream.Dispose();
        throw new InvalidDataException("Forge profile file is too large.");
    }
}
