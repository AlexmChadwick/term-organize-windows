// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>What happened to a replacement of the stored user data.</summary>
public enum UserDataCommit
{
    Saved,
    /// <summary>Nothing changed. The file would drop entries or sections, so the user has to agree first.</summary>
    NeedsConfirmation,
    /// <summary>Nothing changed. Another program left the stored file unreadable.</summary>
    StoredFileUnreadable,
    /// <summary>Nothing changed in memory. The stored file kept changing or could not be accessed.</summary>
    StoredFileBusy,
    /// <summary>Nothing changed. The current file could not be copied to its backup.</summary>
    BackupFailed,
}

/// <summary>The outcome of an import, and what the file would leave out.</summary>
public sealed record UserDataImportResult(UserDataCommit Commit, int SkippedEntries, IReadOnlyList<string> MissingSections)
{
    public bool Imported => Commit == UserDataCommit.Saved;
    public bool SettingsUnreadable { get; init; }
    public string ConfirmationTitle => "Import and replace your data?";

    /// <summary>What the user would lose by continuing. Empty when nothing is left out.</summary>
    public string Warning
    {
        get
        {
            var parts = new List<string>();
            if (SettingsUnreadable)
                parts.Add("Settings can't be read and will be reset to their defaults.");
            if (SkippedEntries > 0)
                parts.Add(SkippedEntries == 1
                    ? "1 entry in this file can't be read and will be left out."
                    : $"{SkippedEntries} entries in this file can't be read and will be left out.");
            if (MissingSections.Count > 0)
                parts.Add($"This file doesn't include {string.Join(", ", MissingSections)}. What you have now will be removed.");
            return string.Join(" ", parts);
        }
    }

    /// <summary>One line for the status area.</summary>
    public string Message(string fileName) => Commit switch
    {
        UserDataCommit.Saved => "Imported " + fileName + ".",
        UserDataCommit.NeedsConfirmation => "Import canceled. Your data was not changed.",
        UserDataCommit.StoredFileUnreadable => "Nothing was imported. Your saved data file was changed by another program and can't be read.",
        UserDataCommit.StoredFileBusy => "Nothing was imported. Your saved data file is busy or can't be accessed. Try again.",
        UserDataCommit.BackupFailed => "Nothing was imported. Your current data could not be backed up.",
        _ => "",
    };
}
