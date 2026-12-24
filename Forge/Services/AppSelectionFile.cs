using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Forge.Models;

namespace Forge.Services;

internal static class AppSelectionFile
{
    private const int MaxBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 4
    };

    private sealed record Selection(int Version, string[] Apps);

    internal static string Key(AppItem app) => app.IsGitHubSource
        ? $"github:{app.GitHubRepo}"
        : $"{app.Source ?? "winget"}:{app.WingetId}";

    internal static void Save(string path, IEnumerable<AppItem> apps)
    {
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        var ids = apps.Where(a => a.IsSelected).Select(Key)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(id => id, StringComparer.OrdinalIgnoreCase);
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                JsonSerializer.Serialize(stream, new Selection(1, ids.ToArray()), Json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    internal static HashSet<string> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxBytes) throw new InvalidDataException("Selection file is too large.");
        var selection = JsonSerializer.Deserialize<Selection>(stream, Json);
        if (selection is not { Version: 1, Apps: not null } || selection.Apps.Length > 1000 ||
            selection.Apps.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 250))
            throw new InvalidDataException("Unsupported Forge selection file.");

        return selection.Apps.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
