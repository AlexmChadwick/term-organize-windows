// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// Replaces a file through a unique temporary name in the same directory, so a concurrent
/// reader sees the old file or the new file, never a partial one, and two writers never
/// share a temp path. The previous generation can be kept beside the live file as a backup.
/// </summary>
internal static class AtomicFile
{
    public static string TempPathFor(string path) => path + "." + Guid.NewGuid().ToString("N") + ".tmp";

    /// <summary>Writes <paramref name="bytes"/> to <paramref name="path"/> atomically. Throws on failure.</summary>
    public static void WriteAllBytes(string path, byte[] bytes)
    {
        var temp = TempPathFor(path);
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>
    /// Best-effort atomic copy of <paramref name="source"/> over <paramref name="destination"/>.
    /// A missing or locked source is ignored so a backup never blocks the real write.
    /// </summary>
    public static void CopyOver(string source, string destination)
    {
        var temp = TempPathFor(destination);
        try
        {
            File.Copy(source, temp);
            File.Move(temp, destination, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temp);
        }
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
