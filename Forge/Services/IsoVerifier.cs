using System.IO;
using System.Security.Cryptography;

namespace Forge.Services;

internal static class IsoVerifier
{
    internal static async Task<string> HashAsync(Stream input, IProgress<int> progress, CancellationToken token)
    {
        if (input.Length == 0) throw new InvalidDataException("Empty file.");
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[1024 * 1024];
        int previous = -1;
        int count;
        while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
        {
            token.ThrowIfCancellationRequested();
            sha.AppendData(buffer, 0, count);
            int percent = (int)(100d * input.Position / input.Length);
            if (percent != previous) progress.Report(percent);
            previous = percent;
        }
        token.ThrowIfCancellationRequested();
        return Convert.ToHexString(sha.GetHashAndReset());
    }
}
