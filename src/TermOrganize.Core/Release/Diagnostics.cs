// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;

namespace TermOrganize.Core;

public static class DiagnosticSummary
{
    /// <summary>Exception messages, paths, data bags and custom properties may contain user input.</summary>
    public static string Describe(Exception? error)
    {
        if (error is null) return "Unknown exception";
        var parts = new List<string>();
        for (var current = error; current is not null && parts.Count < 8; current = current.InnerException)
        {
            var part = $"{current.GetType().Name} (0x{current.HResult:X8})";
            foreach (var frame in new StackTrace(current, false).GetFrames())
            {
                var method = frame.GetMethod();
                if (method?.DeclaringType is not { } type ||
                    type.Namespace?.StartsWith("TermOrganize", StringComparison.Ordinal) != true) continue;
                part += $" at {type.Name}.{method.Name}";
                break;
            }
            parts.Add(part);
        }
        return string.Join(" -> ", parts);
    }
}

/// <summary>Each diagnostic run starts empty, even when reusing an output folder.</summary>
public sealed class DiagnosticStore : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("term-organize-check-");
    public UserDataStore Store { get; }

    public DiagnosticStore() => Store = new UserDataStore(Path.Combine(_directory.FullName, "UserData.json"));

    public void Dispose()
    {
        Store.StopWatching();
        try { _directory.Delete(recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
