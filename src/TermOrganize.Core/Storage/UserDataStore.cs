// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Security.Cryptography;
using System.Text.Json;

namespace TermOrganize.Core;

/// <summary>
/// Plans, watchlist, bookmarks and preferences as JSON. Saves are written immediately
/// so a closed window does not drop an edit. iCloud is not available on Windows;
/// <see cref="ExportTo"/> and <see cref="ImportReplacing"/> move the same file between machines.
/// A save that finds a newer file on disk merges plans it did not also edit, and keeps
/// the on-disk copy of a plan both sides edited.
/// </summary>
public sealed class UserDataStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private bool _applyingRemote;
    private bool _writing;
    private int _version = UserData.SupportedVersion;
    private UserData _baseline = new();
    private string _diskHash = "";
    private DateTime _diskWriteTimeUtc;
    private FileSystemWatcher? _watcher;
    private Timer? _reloadTimer;
    private TimeSpan _reloadDelay = TimeSpan.FromMilliseconds(300);
    internal Func<string, byte[]> ReadForChanges { get; init; } = File.ReadAllBytes;

    public AppPreferences Preferences { get; private set; } = new();
    public List<SavedCourse> Saved { get; private set; } = [];
    public List<RecentCourse> Recents { get; private set; } = [];
    public List<SchedulePlan> Plans { get; private set; } = [];
    public List<WatchItem> Watchlist { get; private set; } = [];
    public List<string> SearchHistory { get; private set; } = [];
    public List<DegreePlan> DegreePlans { get; private set; } = [];

    public Action? OnPlansChanged { get; set; }
    public Action? DidChange { get; set; }
    /// <summary>Raised after an outside edit is reloaded, or folded in on the next save.</summary>
    public event Action? ExternalEditApplied;
    public bool IsApplyingRemoteChanges => _applyingRemote;

    public UserDataStore(string? filePath = null)
    {
        _path = filePath ?? DefaultPath();
        lock (_gate)
            LoadInitial();
    }

    public static string DefaultPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "TermOrganize", "UserData.json");
    }

    public string FilePath => _path;

    /// <summary>
    /// Reloads when another process writes this file. Events are debounced so a temp-file
    /// rename settles into one read. The revision checked before each save is the SHA-256
    /// of the file bytes, recorded with the UTC write time.
    /// </summary>
    public void WatchForExternalEdits(TimeSpan? debounce = null)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        StartWatching(new FileSystemWatcher(directory, Path.GetFileName(_path)), debounce);
    }

    internal void StartWatching(FileSystemWatcher watcher, TimeSpan? debounce)
    {
        StopWatching();
        _reloadDelay = debounce is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(300);
        _reloadTimer = new Timer(_ => ReloadFromDisk(), null, Timeout.Infinite, Timeout.Infinite);
        watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime;
        watcher.Changed += OnDiskEvent;
        watcher.Created += OnDiskEvent;
        watcher.Renamed += OnDiskEvent;
        watcher.Error += OnWatcherError;
        _watcher = watcher;
        watcher.EnableRaisingEvents = true;
    }

    public void StopWatching()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnDiskEvent;
            _watcher.Created -= OnDiskEvent;
            _watcher.Renamed -= OnDiskEvent;
            _watcher.Error -= OnWatcherError;
            _watcher.Dispose();
            _watcher = null;
        }
        _reloadTimer?.Dispose();
        _reloadTimer = null;
    }

    public UserData Data() => new()
    {
        Version = _version,
        Preferences = Preferences,
        Saved = Saved,
        Recents = Recents,
        Plans = Plans,
        Watchlist = Watchlist,
        SearchHistory = SearchHistory,
        DegreePlans = DegreePlans,
    };

    public void ReplacePreferences(AppPreferences preferences)
    {
        Preferences = preferences;
        Save();
    }

    public List<SavedCourse> SavedCourses(string termCode) =>
        Saved.Where(s => s.TermCode == termCode).OrderByDescending(s => s.SavedAt).ToList();

    public bool IsSaved(CourseKey key, string termCode) =>
        Saved.Any(s => s.Key == key && s.TermCode == termCode);

    public void ToggleSaved(CourseKey key, string termCode)
    {
        var index = Saved.FindIndex(s => s.Key == key && s.TermCode == termCode);
        if (index >= 0) Saved.RemoveAt(index);
        else Saved.Insert(0, new SavedCourse { TermCode = termCode, Key = key, SavedAt = DateTimeOffset.UtcNow });
        Save();
    }

    public List<RecentCourse> RecentsIn(string termCode) => Recents.Where(r => r.TermCode == termCode).ToList();

    public void RecordView(CourseKey key, string termCode)
    {
        Recents.RemoveAll(r => r.Key == key && r.TermCode == termCode);
        Recents.Insert(0, new RecentCourse { TermCode = termCode, Key = key, ViewedAt = DateTimeOffset.UtcNow });
        if (Recents.Count > 30) Recents.RemoveRange(30, Recents.Count - 30);
        Save();
    }

    public void ClearRecents()
    {
        Recents.Clear();
        Save();
    }

    public void RecordSearch(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length < 2) return;
        SearchHistory.RemoveAll(s => s.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        SearchHistory.Insert(0, trimmed);
        if (SearchHistory.Count > 12) SearchHistory.RemoveRange(12, SearchHistory.Count - 12);
        Save();
    }

    public void ClearSearchHistory()
    {
        SearchHistory.Clear();
        Save();
    }

    public List<SchedulePlan> PlansIn(string termCode) =>
        Plans.Where(p => p.TermCode == termCode)
            .OrderByDescending(p => p.IsPrimary)
            .ThenByDescending(p => p.UpdatedAt)
            .ToList();

    public SchedulePlan? Plan(Guid id) => Plans.FirstOrDefault(p => p.Id == id);

    public SchedulePlan? PrimaryPlan(string termCode) =>
        Plans.FirstOrDefault(p => p.TermCode == termCode && p.IsPrimary);

    public SchedulePlan CreatePlan(string name, string termCode)
    {
        var plan = new SchedulePlan
        {
            Name = name,
            TermCode = termCode,
            IsPrimary = !Plans.Any(p => p.TermCode == termCode),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        Plans.Add(plan);
        PlansChanged();
        return plan;
    }

    public void Update(SchedulePlan plan)
    {
        var index = Plans.FindIndex(p => p.Id == plan.Id);
        if (index < 0) return;
        plan.UpdatedAt = DateTimeOffset.UtcNow;
        Plans[index] = plan;
        PlansChanged();
    }

    public void UpdatePlan(Guid id, Action<SchedulePlan> change)
    {
        var plan = Plan(id);
        if (plan is null) return;
        change(plan);
        plan.UpdatedAt = DateTimeOffset.UtcNow;
        PlansChanged();
    }

    public void DeletePlan(Guid id)
    {
        var plan = Plan(id);
        if (plan is null) return;
        Plans.RemoveAll(p => p.Id == id);
        if (plan.IsPrimary)
        {
            var next = Plans.FirstOrDefault(p => p.TermCode == plan.TermCode);
            if (next is not null) next.IsPrimary = true;
        }
        PlansChanged();
    }

    public SchedulePlan? DuplicatePlan(Guid id)
    {
        var plan = Plan(id);
        if (plan is null) return null;
        var copy = JsonSerializer.Deserialize<SchedulePlan>(JsonSerializer.Serialize(plan, AppJson.UserData), AppJson.UserData)!;
        copy.Id = Guid.NewGuid();
        copy.Name = plan.Name + " Copy";
        copy.IsPrimary = false;
        copy.CreatedAt = DateTimeOffset.UtcNow;
        copy.UpdatedAt = DateTimeOffset.UtcNow;
        Plans.Add(copy);
        PlansChanged();
        return copy;
    }

    public void SetPrimary(Guid id)
    {
        var target = Plan(id);
        if (target is null) return;
        foreach (var plan in Plans.Where(p => p.TermCode == target.TermCode))
            plan.IsPrimary = plan.Id == id;
        PlansChanged();
    }

    public bool AddCourse(CourseKey key, Guid planId, bool required = true, double? credits = null)
    {
        var added = false;
        UpdatePlan(planId, plan =>
        {
            if (plan.Contains(key)) return;
            plan.Courses.Add(new PlanCourse { Key = key, IsRequired = required, ColorIndex = plan.NextColorIndex, Credits = credits });
            added = true;
        });
        return added;
    }

    public void RemoveCourse(CourseKey key, Guid planId, IEnumerable<string>? sectionsOfCourse = null)
    {
        var crns = sectionsOfCourse?.ToHashSet(StringComparer.Ordinal) ?? [];
        UpdatePlan(planId, plan =>
        {
            plan.Courses.RemoveAll(c => c.Key == key);
            if (crns.Count > 0)
            {
                plan.SelectedCRNs.RemoveAll(crns.Contains);
                plan.FavoriteCombinations.RemoveAll(combo => combo.Any(crns.Contains));
            }
        });
    }

    public void RemoveCourseRow(Guid rowId, Guid planId, IEnumerable<string> sectionsOfCourse) =>
        UpdatePlan(planId, plan => PlanEditing.RemoveRow(rowId, plan, sectionsOfCourse));

    public List<WatchItem> WatchItems(string termCode) => Watchlist.Where(w => w.TermCode == termCode).ToList();

    public bool IsWatching(string crn, string termCode) =>
        Watchlist.Any(w => w.Crn == crn && w.TermCode == termCode);

    public void Watch(CourseSection section, string courseTitle, string termCode)
    {
        if (IsWatching(section.Crn, termCode)) return;
        Watchlist.Insert(0, new WatchItem
        {
            TermCode = termCode,
            Crn = section.Crn,
            CourseKey = section.CourseKey,
            CourseTitle = courseTitle,
            SectionLabel = $"{section.ClassType} · Section {section.SectionNumber}",
            LastSeatsRemaining = section.SeatsRemaining,
            LastWaitlistRemaining = section.WaitlistRemaining,
            LastWaitlistCount = section.WaitlistCount,
            SeatCapacity = section.SeatCapacity,
            LastCheckedAt = DateTimeOffset.UtcNow,
        });
        Save();
    }

    public void Unwatch(string crn, string termCode)
    {
        Watchlist.RemoveAll(w => w.Crn == crn && w.TermCode == termCode);
        Save();
    }

    public void ToggleWatch(CourseSection section, string courseTitle, string termCode)
    {
        if (IsWatching(section.Crn, termCode)) Unwatch(section.Crn, termCode);
        else Watch(section, courseTitle, termCode);
    }

    public void UpdateWatchItem(WatchItem item)
    {
        var index = Watchlist.FindIndex(w => w.Id == item.Id);
        if (index < 0) return;
        Watchlist[index] = item;
        Save();
    }

    public void ReplaceWatchlist(IReadOnlyList<WatchItem> items)
    {
        Watchlist = items.ToList();
        Save();
    }

    public DegreePlan? DegreePlan(Guid id) => DegreePlans.FirstOrDefault(p => p.Id == id);

    public DegreePlan? PrimaryDegreePlan =>
        DegreePlans.FirstOrDefault(p => p.IsPrimary) ?? DegreePlans.MaxBy(p => p.UpdatedAt);

    public List<DegreePlan> SortedDegreePlans =>
        DegreePlans.OrderByDescending(p => p.IsPrimary).ThenByDescending(p => p.UpdatedAt).ToList();

    public DegreePlan AddDegreePlan(DegreePlan plan)
    {
        plan.SortTerms();
        if (DegreePlans.Count == 0) plan.IsPrimary = true;
        if (plan.IsPrimary)
            foreach (var existing in DegreePlans) existing.IsPrimary = false;
        DegreePlans.Add(plan);
        Save();
        return plan;
    }

    public void UpdateDegreePlan(Guid id, Action<DegreePlan> change)
    {
        var plan = DegreePlan(id);
        if (plan is null) return;
        change(plan);
        plan.SortTerms();
        plan.UpdatedAt = DateTimeOffset.UtcNow;
        Save();
    }

    public void DeleteDegreePlan(Guid id)
    {
        var wasPrimary = DegreePlan(id)?.IsPrimary ?? false;
        DegreePlans.RemoveAll(p => p.Id == id);
        if (wasPrimary && DegreePlans.Count > 0)
            DegreePlans.MaxBy(p => p.UpdatedAt)!.IsPrimary = true;
        Save();
    }

    public void SetPrimaryDegreePlan(Guid id)
    {
        foreach (var plan in DegreePlans) plan.IsPrimary = plan.Id == id;
        Save();
    }

    /// <summary>Replaces a stored plan's contents, keeping its id, primary flag and created time.</summary>
    public void ReplaceDegreePlan(Guid id, DegreePlan plan)
    {
        UpdateDegreePlan(id, stored =>
        {
            var keepId = stored.Id;
            var keepPrimary = stored.IsPrimary;
            var keepCreated = stored.CreatedAt;
            CopyDegreePlan(plan, stored);
            stored.Id = keepId;
            stored.IsPrimary = keepPrimary;
            stored.CreatedAt = keepCreated;
        });
    }

    /// <summary>Courses the primary degree plan lists as completed (or in progress).</summary>
    public HashSet<CourseKey> CompletedCourseKeys => PrimaryDegreePlan?.CompletedKeys ?? [];

    /// <summary>Where the primary degree plan schedules a course, if anywhere.</summary>
    public DegreePlanTerm? PlannedTerm(CourseKey key) =>
        PrimaryDegreePlan?.Terms.FirstOrDefault(term => term.Courses.Any(course => course.Key == key));

    public void ResetAll(bool keepingPreferences = false)
    {
        if (!keepingPreferences) Preferences = new AppPreferences();
        Saved.Clear();
        Recents.Clear();
        Plans.Clear();
        Watchlist.Clear();
        SearchHistory.Clear();
        DegreePlans.Clear();
        PlansChanged();
    }

    public void ExportTo(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(Data(), AppJson.UserData));
    }

    /// <summary>
    /// Replaces the stored data with an exported file. Memory and callbacks change only after the
    /// new file is written and the old one is backed up. A file that would drop entries, or that has
    /// no section for data stored now, needs <paramref name="allowPartial"/>.
    /// Throws <see cref="JsonException"/> when the file is not a usable export.
    /// </summary>
    public UserDataImportResult ImportReplacing(string path, bool allowPartial = false)
    {
        var file = ReadFileData(File.ReadAllBytes(path), strict: true);
        List<string> missing;
        lock (_gate) missing = SectionsLostBy(file.Sections);
        var commit = !allowPartial && (file.Skipped.SettingsUnreadable || file.Skipped.Count > 0 || missing.Count > 0)
            ? UserDataCommit.NeedsConfirmation
            : Apply(file.Data, remote: false);
        return new UserDataImportResult(commit, file.Skipped.Count, missing)
        {
            SettingsUnreadable = file.Skipped.SettingsUnreadable,
        };
    }

    private List<string> SectionsLostBy(HashSet<string> present)
    {
        var lost = new List<string>();
        void Check(string section, bool stored, string label)
        {
            if (stored && !present.Contains(section)) lost.Add(label);
        }
        Check("preferences", !UserDataMerge.Same(Preferences, new AppPreferences()), "settings");
        Check("plans", Plans.Count > 0, "schedules");
        Check("degreePlans", DegreePlans.Count > 0, "degree plans");
        Check("watchlist", Watchlist.Count > 0, "the watchlist");
        Check("saved", Saved.Count > 0, "saved courses");
        Check("recents", Recents.Count > 0, "recent courses");
        Check("searchHistory", SearchHistory.Count > 0, "search history");
        return lost;
    }

    private sealed record FileContents(UserData Data, HashSet<string> Sections, SkippedEntries Skipped);

    /// <summary>
    /// Reads a user data file. The first load is lenient, so one damaged section does not hide the
    /// rest. A strict read is for a file that would replace good data: it rejects a repeated or
    /// mistyped section, and a section with entries when none of them can be read.
    /// </summary>
    private static FileContents ReadFileData(ReadOnlyMemory<byte> bytes, bool strict)
    {
        if (bytes.Span.StartsWith(System.Text.Encoding.UTF8.Preamble))
            bytes = bytes[System.Text.Encoding.UTF8.Preamble.Length..];
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions
        {
            AllowTrailingCommas = AppJson.UserData.AllowTrailingCommas,
            CommentHandling = AppJson.UserData.ReadCommentHandling,
        });
        try
        {
            var root = document.RootElement;
            var sections = ReadSections(root, strict);
            var skipped = new SkippedEntries();
            var data = UserDataConverter.ReadObject(root, AppJson.UserData, skipped);
            if (strict)
            {
                RequireEntries(root, "saved", data.Saved.Count);
                RequireEntries(root, "recents", data.Recents.Count);
                RequireEntries(root, "plans", data.Plans.Count);
                RequireEntries(root, "watchlist", data.Watchlist.Count);
                RequireEntries(root, "searchHistory", data.SearchHistory.Count);
                RequireEntries(root, "degreePlans", data.DegreePlans.Count);
            }
            return new FileContents(data, sections, skipped);
        }
        catch (InvalidOperationException error)
        {
            // Names and strings are decoded on access, and a lone surrogate escape fails there.
            throw new JsonException("The file has text that is not valid Unicode.", error);
        }
    }

    private static HashSet<string> ReadSections(JsonElement root, bool strict)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Expected a Term Organize user data file.");
        var sections = new HashSet<string>(StringComparer.Ordinal);
        var versions = 0;
        foreach (var property in root.EnumerateObject())
        {
            var name = property.Name;
            if (name == "version")
            {
                versions++;
                if (strict && (versions > 1 || property.Value.ValueKind != JsonValueKind.Number || !property.Value.TryGetInt32(out _)))
                    throw new JsonException("The file's version is repeated or is not a whole number.");
                continue;
            }
            JsonValueKind expected;
            switch (name)
            {
                case "preferences":
                    expected = JsonValueKind.Object;
                    break;
                case "saved" or "recents" or "plans" or "watchlist" or "searchHistory" or "degreePlans":
                    expected = JsonValueKind.Array;
                    break;
                default:
                    continue;
            }
            var valid = property.Value.ValueKind == expected;
            if (strict && (!valid || sections.Contains(name)))
                throw new JsonException($"The {name} section is repeated or has the wrong type.");
            if (valid) sections.Add(name);
        }
        // Even an empty export names its sections.
        if (sections.Count == 0) throw new JsonException("Expected a Term Organize user data file.");
        return sections;
    }

    private static void RequireEntries(JsonElement root, string name, int read)
    {
        if (read == 0 && root.TryGetProperty(name, out var section) && section.GetArrayLength() > 0)
            throw new JsonException($"No entry in the {name} section can be read.");
    }

    public void FlushNow() => Save(report: true);

    /// <summary>
    /// Applies values from another device. Each save replaces the value with the same id
    /// (or is inserted) and each delete removes one. The file is written immediately and
    /// <see cref="DidChange"/> is not called, so the change is not sent back.
    /// </summary>
    public void ApplyRemoteChanges(IReadOnlyList<CloudSyncEntity> saves, IReadOnlyList<CloudSyncKey> deletes)
    {
        if (saves.Count == 0 && deletes.Count == 0) return;
        var updated = Data().ApplyingCloudChanges(saves, deletes);
        var plansChanged = !SamePlans(updated.Plans, Plans);
        _applyingRemote = true;
        Preferences = updated.Preferences;
        Saved = updated.Saved;
        Watchlist = updated.Watchlist;
        DegreePlans = updated.DegreePlans;
        if (plansChanged) Plans = updated.Plans;
        _applyingRemote = false;
        var merged = WriteFile();
        if (merged) ExternalEditApplied?.Invoke();
        if (plansChanged) OnPlansChanged?.Invoke();
    }

    /// <summary>
    /// Replaces everything stored. Memory changes and callbacks run only when the result is
    /// <see cref="UserDataCommit.Saved"/>. A write error is thrown and also changes nothing in memory.
    /// </summary>
    public UserDataCommit Apply(UserData data, bool remote)
    {
        bool merged, plansChanged;
        lock (_gate)
        {
            var before = Plans;
            var commit = WriteFileLocked(data, out merged);
            if (commit != UserDataCommit.Saved) return commit;
            plansChanged = !SamePlans(Plans, before);
        }
        if (!remote) DidChange?.Invoke();
        if (merged) ExternalEditApplied?.Invoke();
        if (plansChanged) OnPlansChanged?.Invoke();
        return UserDataCommit.Saved;
    }

    private void PlansChanged()
    {
        Save();
        OnPlansChanged?.Invoke();
    }

    private void Save(bool report = true)
    {
        if (_applyingRemote) return;
        var merged = WriteFile();
        if (report) DidChange?.Invoke();
        if (merged) ExternalEditApplied?.Invoke();
    }

    private bool WriteFile()
    {
        lock (_gate)
        {
            WriteFileLocked(null, out var merged);
            return merged;
        }
    }

    /// <summary>
    /// Writes the current memory, or <paramref name="replacement"/> when there is one. When the file
    /// hash or write time no longer matches the last load, plans edited on only one side are merged
    /// and a plan edited on both sides keeps the disk copy. A replacement needs a backup of the
    /// current file, and enters memory only after it is on disk.
    /// </summary>
    private UserDataCommit WriteFileLocked(UserData? replacement, out bool merged)
    {
        merged = false;
        _writing = true;
        try
        {
            var data = replacement ?? Data();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) Thread.Sleep(15);
                if (!TryReadDisk(out _, out var diskData, out var changed, out var unreadable))
                    continue;
                if (unreadable)
                    return UserDataCommit.StoredFileUnreadable;
                if (changed && diskData is not null)
                {
                    data = UserDataMerge.Merge(_baseline, data, diskData);
                    if (replacement is null) AssignFrom(data);
                    merged = true;
                }
                data.LinkDegreeRows();
                StampDegreePlanRevisions(_baseline, data);
                var payload = JsonSerializer.SerializeToUtf8Bytes(data, AppJson.UserData);
                var written = UserDataMerge.Clone(data);
                var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (File.Exists(_path))
                {
                    try { File.Copy(_path, _path + ".bak", overwrite: true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        if (replacement is not null) return UserDataCommit.BackupFailed;
                        if (ex is UnauthorizedAccessException) throw;
                    }
                }
                var temp = _path + ".tmp";
                File.WriteAllBytes(temp, payload);
                File.Move(temp, _path, overwrite: true);
                var hash = Hash(payload);
                try
                {
                    // Another process saved over this write. Merge with its copy and try again.
                    if (Hash(File.ReadAllBytes(_path)) != hash) continue;
                }
                catch (IOException)
                {
                    // The move already succeeded. A later change still fails the next hash check.
                }
                if (replacement is not null) AssignFrom(data);
                _baseline = written;
                _diskHash = hash;
                _diskWriteTimeUtc = DiskWriteTimeUtc();
                return UserDataCommit.Saved;
            }
            return UserDataCommit.StoredFileBusy;
        }
        finally
        {
            _writing = false;
        }
    }

    private void LoadInitial()
    {
        if (!File.Exists(_path))
        {
            Adopt(new UserData(), "");
            return;
        }
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(_path);
        }
        catch (IOException)
        {
            Adopt(new UserData(), "");
            return;
        }
        var hash = Hash(bytes);
        try { Adopt(ReadFileData(bytes, strict: false).Data, hash); }
        catch (JsonException) { Adopt(new UserData(), hash); }
    }

    private void OnDiskEvent(object? sender, FileSystemEventArgs e) => ScheduleReload();

    // Events were dropped, and one of them may have been for this file.
    private void OnWatcherError(object? sender, ErrorEventArgs e) => ScheduleReload();

    private void ScheduleReload()
    {
        try { _reloadTimer?.Change(_reloadDelay, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    private void ReloadFromDisk()
    {
        var notify = false;
        var wrote = false;
        lock (_gate)
        {
            if (_writing)
            {
                ScheduleReload();
                return;
            }
            if (!TryReadDisk(out var hash, out var disk, out var changed, out var unreadable))
            {
                // Regaining read access may not raise another event.
                ScheduleReload();
                return;
            }
            if (unreadable || !changed) return;
            if (disk is null)
            {
                Adopt(new UserData(), "");
                notify = true;
            }
            else if (UserDataMerge.Same(Data(), _baseline))
            {
                Adopt(disk, hash);
                notify = true;
            }
            else
            {
                WriteFileLocked(null, out wrote);
                notify = true;
            }
        }
        if (wrote) DidChange?.Invoke();
        if (notify) ExternalEditApplied?.Invoke();
    }

    /// <summary>
    /// False on a transient read error. <paramref name="changed"/> is true when the SHA-256
    /// no longer matches the last load. A newer write time with the same hash is not a change.
    /// <paramref name="unreadable"/> means the bytes are not usable UserData JSON, so a save must not replace them.
    /// </summary>
    private bool TryReadDisk(out string hash, out UserData? data, out bool changed, out bool unreadable)
    {
        hash = "";
        data = null;
        changed = false;
        unreadable = false;
        // File.Exists can also return false for access errors. Only a missing file
        // should be treated as an outside deletion.
        byte[] bytes;
        try { bytes = ReadForChanges(_path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            changed = _diskHash.Length > 0;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        hash = Hash(bytes);
        if (hash == _diskHash)
        {
            var mtime = DiskWriteTimeUtc();
            if (mtime != _diskWriteTimeUtc) _diskWriteTimeUtc = mtime;
            return true;
        }
        changed = true;
        try { data = ReadFileData(bytes, strict: true).Data; }
        catch (JsonException) { unreadable = true; }
        return true;
    }

    private void Adopt(UserData data, string hash)
    {
        AssignFrom(data);
        _baseline = UserDataMerge.Clone(data);
        _diskHash = hash;
        _diskWriteTimeUtc = DiskWriteTimeUtc();
    }

    private DateTime DiskWriteTimeUtc()
    {
        try { return File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : default; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    private void AssignFrom(UserData data)
    {
        _version = data.Version;
        Preferences = data.Preferences;
        Saved = data.Saved;
        Recents = data.Recents;
        Plans = data.Plans;
        Watchlist = data.Watchlist;
        SearchHistory = data.SearchHistory;
        DegreePlans = data.DegreePlans;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>
    /// A new degree plan starts at revision 1. A plan whose contents changed, and whose
    /// revision was not already advanced, increments by one.
    /// </summary>
    private static void StampDegreePlanRevisions(UserData baseline, UserData current)
    {
        var previous = new Dictionary<Guid, DegreePlan>();
        foreach (var plan in baseline.DegreePlans)
            previous[plan.Id] = plan;
        foreach (var plan in current.DegreePlans)
        {
            if (!previous.TryGetValue(plan.Id, out var before))
            {
                if (plan.Revision < 1) plan.Revision = 1;
                continue;
            }
            var shown = Math.Max(before.Revision, 1);
            if (SamePlanIgnoringRevision(before, plan))
            {
                if (plan.Revision < 1) plan.Revision = shown;
                continue;
            }
            if (plan.Revision <= before.Revision)
                plan.Revision = shown + 1;
        }
    }

    private static bool SamePlanIgnoringRevision(DegreePlan left, DegreePlan right)
    {
        var a = UserDataMerge.Clone(left);
        var b = UserDataMerge.Clone(right);
        a.Revision = 0;
        b.Revision = 0;
        return UserDataMerge.Same(a, b);
    }

    private static bool SamePlans(List<SchedulePlan> a, List<SchedulePlan> b) =>
        a.Count == b.Count && a.Select(p => p.Id).SequenceEqual(b.Select(p => p.Id));

    private static void CopyDegreePlan(DegreePlan source, DegreePlan target)
    {
        var copy = JsonSerializer.Deserialize<DegreePlan>(JsonSerializer.Serialize(source, AppJson.UserData), AppJson.UserData)!;
        target.Name = copy.Name;
        target.Program = copy.Program;
        target.StudentName = copy.StudentName;
        target.StudentID = copy.StudentID;
        target.Completed = copy.Completed;
        target.Terms = copy.Terms;
        target.IsPrimary = copy.IsPrimary;
        target.ImportedFrom = copy.ImportedFrom;
        target.PrintedAt = copy.PrintedAt;
        target.CreatedAt = copy.CreatedAt;
        target.UpdatedAt = copy.UpdatedAt;
        target.CatalogYear = copy.CatalogYear;
        target.CatalogProgramPath = copy.CatalogProgramPath;
        target.CatalogProgramTitle = copy.CatalogProgramTitle;
        target.ConcentrationID = copy.ConcentrationID;
        target.Substitutions = copy.Substitutions;
        target.Equivalences = copy.Equivalences;
    }
}
