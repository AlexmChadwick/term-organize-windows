// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>Only known type directories and a single escaped filename belong in a sync path.</summary>
internal static class SyncPaths
{
    public static string Root(string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var ancestors = new Stack<DirectoryInfo>();
        for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
            ancestors.Push(directory);
        foreach (var directory in ancestors) CheckEntry(directory);
        return root;
    }

    public static string Metadata(string path)
    {
        var file = new FileInfo(path);
        Root(file.DirectoryName!);
        CheckEntry(file);
        return file.FullName;
    }

    public static string TypeDirectory(string root, CloudSyncRecordType type)
    {
        var name = Enum.GetName(type) ?? throw new InvalidDataException("Unknown sync folder type.");
        var directory = Path.Combine(root, name);
        CheckEntry(new DirectoryInfo(directory));
        return directory;
    }

    public static string Record(string root, CloudSyncKey key)
    {
        var path = Path.Combine(TypeDirectory(root, key.Type), RecordFileName(key));
        CheckEntry(new FileInfo(path));
        return path;
    }

    public static string RecordFileName(CloudSyncKey key)
    {
        if (!Enum.IsDefined(key.Type)) throw new InvalidDataException("Unknown sync folder type.");
        var name = key.RecordName;
        if (string.IsNullOrEmpty(name) || name is "." or ".." || name.Length > 255
            || name.Any(c => c is '/' or '\\' or ':' || char.IsControl(c)))
            throw new InvalidDataException("Invalid sync record name.");

        // Spaces and the pipe in saved-course and watch keys are part of the ID.
        var leaf = Uri.EscapeDataString(name) + ".json";
        var stem = leaf[..leaf.IndexOf('.')].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL"
            or ['C', 'O', 'M', >= '1' and <= '9'] or ['L', 'P', 'T', >= '1' and <= '9'])
            throw new InvalidDataException("Reserved sync record name.");

        return leaf;
    }

    public static void Replace(string path, byte[] contents)
    {
        // Never open an existing staging file for writing, even if it looks
        // like a regular file. It could be another hard link to unrelated data.
        var temp = path + ".tmp";
        CheckEntry(new FileInfo(temp));
        var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (file) file.Write(contents);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            // Only clean up after our own successful CreateNew.
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    public static void CheckEntry(FileSystemInfo entry)
    {
        // LinkTarget covers junctions and dangling links. Cloud file placeholders
        // can also have the reparse flag without redirecting to a different path.
        if (entry.LinkTarget is not null)
            throw new IOException("Folder sync cannot use a symbolic link or junction.");
    }
}
