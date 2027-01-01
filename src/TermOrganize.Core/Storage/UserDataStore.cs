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
    private const string RecoveryMessage = "Could not read UserData.json. Restore UserData.json.bak if available, move UserData.json aside, or use Import data in Settings.";
    private static readonly TimeSpan WriterLockWait = TimeSpan.FromSeconds(2);

    private readonly string _path;
    private readonly object _gate = new();
    private bool _applyingRemote;
    private bool _writing;
    private UserData _baseline = new();
    private string _diskHash = "";
    private DateTime _diskWriteTimeUtc;
    private FileSystemWatcher? _watcher;
    private Timer? _reloadTimer;
    private TimeSpan _reloadDelay = TimeSpan.FromMilliseconds(300);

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
    public string? ReadWarning { get; private set; }

    /// <summary>
    /// Reloads when another process writes this file. Events are debounced so a temp-file
    /// rename settles into one read. The revision checked before each save is the SHA-256
    /// of the file bytes, recorded with the UTC write time.
    /// </summary>
    public void WatchForExternalEdits(TimeSpan? debounce = null)
    {
        StopWatching();
        _reloadDelay = debounce is { } delay && delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(300);
        var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        _reloadTimer = new Timer(_ => ReloadFromDisk(), null, Timeout.Infinite, Timeout.Infinite);
        var watcher = new FileSystemWatcher(directory, Path.GetFileName(_path))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
        };
        watcher.Changed += OnDiskEvent;
        watcher.Created += OnDiskEvent;
        watcher.Deleted += OnDiskEvent;
        watcher.Renamed += OnDiskEvent;
        watcher.Error += OnWatcherError;
        _watcher = watcher;
        watcher.EnableRaisingEvents = true;
        // Catch edits between the initial load and subscription.
        ScheduleReload();
    }

    public void StopWatching()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnDiskEvent;
            _watcher.Created -= OnDiskEvent;
            _watcher.Deleted -= OnDiskEvent;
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
        Preferences = Preferences,
        Saved = Saved,
        Recents = Recents,
        Plans = Plans,
        Watchlist = Watchlist,
        SearchHistory = SearchHistory,
        DegreePlans = DegreePlans,
    };

    public void ReplacePreferences(AppPreferences preferences) => Edit(() => Preferences = preferences);

    public void UpdatePreferences(Action<AppPreferences> change) => Edit(() => change(Preferences));

    public List<SavedCourse> SavedCourses(string termCode) =>
        Saved.Where(s => s.TermCode == termCode).OrderByDescending(s => s.SavedAt).ToList();

    public bool IsSaved(CourseKey key, string termCode) =>
        Saved.Any(s => s.Key == key && s.TermCode == termCode);

    public void ToggleSaved(CourseKey key, string termCode) => Edit(() =>
    {
        var index = Saved.FindIndex(s => s.Key == key && s.TermCode == termCode);
        if (index >= 0) Saved.RemoveAt(index);
        else Saved.Insert(0, new SavedCourse { TermCode = termCode, Key = key, SavedAt = DateTimeOffset.UtcNow });
    });

    public List<RecentCourse> RecentsIn(string termCode) => Recents.Where(r => r.TermCode == termCode).ToList();

    public void RecordView(CourseKey key, string termCode) => Edit(() =>
    {
        Recents.RemoveAll(r => r.Key == key && r.TermCode == termCode);
        Recents.Insert(0, new RecentCourse { TermCode = termCode, Key = key, ViewedAt = DateTimeOffset.UtcNow });
        if (Recents.Count > 30) Recents.RemoveRange(30, Recents.Count - 30);
    });

    public void ClearRecents() => Edit(() => Recents.Clear());

    public void RecordSearch(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length < 2) return;
        Edit(() =>
        {
            SearchHistory.RemoveAll(s => s.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            SearchHistory.Insert(0, trimmed);
            if (SearchHistory.Count > 12) SearchHistory.RemoveRange(12, SearchHistory.Count - 12);
        });
    }

    public void ClearSearchHistory() => Edit(() => SearchHistory.Clear());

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
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        Edit(() =>
        {
            plan.IsPrimary = !Plans.Any(p => p.TermCode == termCode);
            Plans.Add(plan);
        }, plansChanged: true);
        return plan;
    }

    public void Update(SchedulePlan plan) => EditIfChanged(() =>
    {
        var index = Plans.FindIndex(p => p.Id == plan.Id);
        if (index < 0) return false;
        plan.UpdatedAt = DateTimeOffset.UtcNow;
        Plans[index] = plan;
        return true;
    }, plansChanged: true);

    public void UpdatePlan(Guid id, Action<SchedulePlan> change) => EditIfChanged(() =>
    {
        var plan = Plan(id);
        if (plan is null) return false;
        change(plan);
        plan.UpdatedAt = DateTimeOffset.UtcNow;
        return true;
    }, plansChanged: true);

    public void DeletePlan(Guid id) => EditIfChanged(() =>
    {
        var plan = Plan(id);
        if (plan is null) return false;
        Plans.RemoveAll(p => p.Id == id);
        if (plan.IsPrimary)
        {
            var next = Plans.FirstOrDefault(p => p.TermCode == plan.TermCode);
            if (next is not null) next.IsPrimary = true;
        }
        return true;
    }, plansChanged: true);

    public SchedulePlan? DuplicatePlan(Guid id)
    {
        SchedulePlan? copy = null;
        EditIfChanged(() =>
        {
            if (Plan(id) is not SchedulePlan plan) return false;
            copy = UserDataMerge.Clone(plan);
            copy.Id = Guid.NewGuid();
            copy.Name = plan.Name + " Copy";
            copy.IsPrimary = false;
            copy.CreatedAt = DateTimeOffset.UtcNow;
            copy.UpdatedAt = DateTimeOffset.UtcNow;
            Plans.Add(copy);
            return true;
        }, plansChanged: true);
        return copy;
    }

    public void SetPrimary(Guid id) => EditIfChanged(() =>
    {
        var target = Plan(id);
        if (target is null) return false;
        foreach (var plan in Plans.Where(p => p.TermCode == target.TermCode))
            plan.IsPrimary = plan.Id == id;
        return true;
    }, plansChanged: true);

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
        EditIfChanged(() =>
        {
            if (IsWatching(section.Crn, termCode)) return false;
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
            return true;
        });
    }

    public void Unwatch(string crn, string termCode) =>
        Edit(() => Watchlist.RemoveAll(w => w.Crn == crn && w.TermCode == termCode));

    public void ToggleWatch(CourseSection section, string courseTitle, string termCode)
    {
        if (IsWatching(section.Crn, termCode)) Unwatch(section.Crn, termCode);
        else Watch(section, courseTitle, termCode);
    }

    public void UpdateWatchItem(WatchItem item)
    {
        EditIfChanged(() =>
        {
            var index = Watchlist.FindIndex(w => w.Id == item.Id);
            if (index < 0) return false;
            Watchlist[index] = item;
            return true;
        });
    }

    /// <summary>Changes only the alert choice, so a check that finished meanwhile keeps its counts.</summary>
    public void SetWaitlistAlert(string id, bool enabled) => EditIfChanged(() =>
    {
        var item = Watchlist.FirstOrDefault(w => w.Id == id);
        if (item is null || item.NotifyOnWaitlist == enabled) return false;
        item.NotifyOnWaitlist = enabled;
        return true;
    });

    public void ReplaceWatchlist(IReadOnlyList<WatchItem> items) => Edit(() => Watchlist = items.ToList());

    internal List<WatchItem> WatchlistCopy()
    {
        lock (_gate) return Watchlist.Select(WatchlistComparison.Clone).ToList();
    }

    /// <summary>
    /// Applies fetched sections to the latest saved watchlist. Edits another process saved during the
    /// fetch are folded in first, and the file stays locked until the result is written, so each
    /// opening is reported by one check. Throws without changing the watchlist when it cannot be saved;
    /// edits already folded in stay in memory and still raise <see cref="ExternalEditApplied"/>.
    /// </summary>
    internal WatchlistComparison.Outcome CommitSeatCheck(
        IReadOnlyDictionary<string, IReadOnlyDictionary<CourseKey, IReadOnlyList<CourseSection>>> live,
        IReadOnlyList<WatchItem> requested,
        IReadOnlyDictionary<string, DateTimeOffset> startedAt)
    {
        WatchlistComparison.Outcome outcome;
        var merged = false;
        try
        {
            lock (_gate)
            {
                using var writer = LockFile();
                merged = FoldInDisk();
                outcome = WatchlistComparison.CompareFetched(Watchlist, live, requested, startedAt: startedAt);
                if (outcome.UpdatedIds.Count > 0)
                {
                    var before = Watchlist;
                    Watchlist = outcome.Items;
                    try
                    {
                        WriteHoldingLock(seatCheck: true);
                    }
                    catch (Exception)
                    {
                        Watchlist = before;
                        throw;
                    }
                }
            }
        }
        catch (Exception)
        {
            // The folded-in edits stay in memory even when the write fails, so tell open pages.
            if (merged) ExternalEditApplied?.Invoke();
            throw;
        }
        if (outcome.UpdatedIds.Count > 0) DidChange?.Invoke();
        if (merged) ExternalEditApplied?.Invoke();
        return outcome;
    }

    public DegreePlan? DegreePlan(Guid id) => DegreePlans.FirstOrDefault(p => p.Id == id);

    public DegreePlan? PrimaryDegreePlan =>
        DegreePlans.FirstOrDefault(p => p.IsPrimary) ?? DegreePlans.MaxBy(p => p.UpdatedAt);

    public List<DegreePlan> SortedDegreePlans =>
        DegreePlans.OrderByDescending(p => p.IsPrimary).ThenByDescending(p => p.UpdatedAt).ToList();

    public DegreePlan AddDegreePlan(DegreePlan plan)
    {
        Edit(() =>
        {
            plan.SortTerms();
            if (DegreePlans.Count == 0) plan.IsPrimary = true;
            if (plan.IsPrimary)
                foreach (var existing in DegreePlans) existing.IsPrimary = false;
            DegreePlans.Add(plan);
        });
        return plan;
    }

    public void UpdateDegreePlan(Guid id, Action<DegreePlan> change) => EditIfChanged(() =>
    {
        var plan = DegreePlan(id);
        if (plan is null) return false;
        change(plan);
        plan.SortTerms();
        plan.UpdatedAt = DateTimeOffset.UtcNow;
        return true;
    });

    public void DeleteDegreePlan(Guid id) => Edit(() =>
    {
        var wasPrimary = DegreePlan(id)?.IsPrimary ?? false;
        DegreePlans.RemoveAll(p => p.Id == id);
        if (wasPrimary && DegreePlans.Count > 0)
            DegreePlans.MaxBy(p => p.UpdatedAt)!.IsPrimary = true;
    });

    public void SetPrimaryDegreePlan(Guid id) => Edit(() =>
    {
        foreach (var plan in DegreePlans) plan.IsPrimary = plan.Id == id;
    });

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

    public void ResetAll(bool keepingPreferences = false) => Edit(() =>
    {
        if (!keepingPreferences) Preferences = new AppPreferences();
        Saved.Clear();
        Recents.Clear();
        Plans.Clear();
        Watchlist.Clear();
        SearchHistory.Clear();
        DegreePlans.Clear();
    }, plansChanged: true);

    public void ExportTo(string path)
    {
        if (Path.GetFullPath(path).Equals(Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase))
        {
            FlushNow();
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(Data(), AppJson.UserData));
    }

    public void ImportReplacing(string path)
    {
        UserData data;
        try
        {
            var root = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(path), AppJson.UserData);
            if (root.ValueKind != JsonValueKind.Object || !root.EnumerateObject().Any(field => field.Name switch
            {
                "preferences" => field.Value.ValueKind == JsonValueKind.Object,
                "saved" or "recents" or "plans" or "watchlist" or "searchHistory" or "degreePlans" =>
                    field.Value.ValueKind == JsonValueKind.Array,
                _ => false,
            })) throw new JsonException();
            data = root.Deserialize<UserData>(AppJson.UserData) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new IOException("Could not import the selected file. Choose a readable Term Organize data file.", ex);
        }
        EditIfChanged(() => { AssignFrom(data); return true; }, importing: true);
    }

    public void FlushNow() => Edit(() => { });

    /// <summary>
    /// Applies values from another device. Each save replaces the value with the same id
    /// (or is inserted) and each delete removes one. The file is written immediately and
    /// <see cref="DidChange"/> is not called, so the change is not sent back.
    /// </summary>
    public void ApplyRemoteChanges(IReadOnlyList<CloudSyncEntity> saves, IReadOnlyList<CloudSyncKey> deletes)
    {
        if (saves.Count == 0 && deletes.Count == 0) return;
        Edit(() =>
        {
            var updated = Data().ApplyingCloudChanges(saves, deletes);
            Preferences = updated.Preferences;
            Saved = updated.Saved;
            Watchlist = updated.Watchlist;
            DegreePlans = updated.DegreePlans;
            if (!SamePlans(updated.Plans, Plans)) Plans = updated.Plans;
        }, remote: true);
    }

    public void Apply(UserData data, bool remote) => Edit(() => AssignFrom(data), remote: remote);

    private void Edit(Action change, bool plansChanged = false, bool remote = false) =>
        EditIfChanged(() => { change(); return true; }, plansChanged, remote);

    // Take both locks before touching live rows. A write can also merge other lists,
    // link schedule rows and stamp revisions, so rollback covers the whole store.
    private void EditIfChanged(Func<bool> change, bool plansChanged = false, bool remote = false, bool importing = false)
    {
        bool merged;
        lock (_gate)
        {
            using var writer = LockFile();
            var before = UserDataMerge.Clone(Data());
            _applyingRemote = remote;
            try
            {
                if (!change()) return;
                plansChanged |= !SamePlans(before.Plans, Plans);
                merged = WriteHoldingLock(importing: importing);
            }
            catch
            {
                AssignFrom(before);
                throw;
            }
            finally
            {
                _applyingRemote = false;
            }
        }
        if (!remote) DidChange?.Invoke();
        if (merged) ExternalEditApplied?.Invoke();
        if (plansChanged) OnPlansChanged?.Invoke();
    }

    /// <summary>
    /// Keeps other processes from saving between this one's read and write.
    /// A timeout fails the save before any file is replaced or change reported.
    /// </summary>
    private FileStream LockFile()
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        try
        {
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw AccessDenied(ex);
        }
        var deadline = Environment.TickCount64 + (long)WriterLockWait.TotalMilliseconds;
        while (true)
        {
            try
            {
                return new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Environment.TickCount64 >= deadline)
                    throw new IOException("Could not lock UserData.json to save changes. Please try again.", ex);
            }
            Thread.Sleep(15);
        }
    }

    private static IOException AccessDenied(UnauthorizedAccessException ex) =>
        new("Could not save UserData.json. Check write permissions and try again.", ex);

    /// <summary>Merges a file another process saved into memory, without writing it back.</summary>
    private bool FoldInDisk()
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (!TryReadDisk(out var hash, out var disk, out var changed, out var unreadable))
            {
                Thread.Sleep(15);
                continue;
            }
            if (unreadable) throw new IOException("The watchlist file could not be read.");
            if (!changed) return false;
            if (disk is null)
            {
                // A deletion during the fetch has the same effect as a watcher reload.
                Adopt(new UserData(), "");
                return true;
            }
            AssignFrom(UserDataMerge.Merge(_baseline, Data(), disk));
            _baseline = UserDataMerge.Clone(disk);
            _diskHash = hash;
            return true;
        }
        throw new IOException("The watchlist file could not be read.");
    }

    private bool WriteHoldingLock(bool seatCheck = false, bool importing = false)
    {
        _writing = true;
        try
        {
            var merged = false;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (!TryReadDisk(out _, out var diskData, out var changed, out var unreadable))
                    continue;
                if (unreadable && !importing) throw new IOException(RecoveryMessage);
                // An outside editor may ignore the lock. Never save or notify from a stale comparison.
                if (seatCheck && changed) throw new IOException("UserData.json changed during the seat check.");
                if (changed && diskData is not null)
                {
                    AssignFrom(UserDataMerge.Merge(_baseline, Data(), diskData));
                    merged = true;
                }
                Data().LinkDegreeRows();
                StampDegreePlanRevisions(_baseline, Data());
                var payload = JsonSerializer.SerializeToUtf8Bytes(Data(), AppJson.UserData);
                var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                if (File.Exists(_path))
                {
                    // Copying a read-only file can leave a read-only backup that blocks the retry.
                    if ((File.GetAttributes(_path) & FileAttributes.ReadOnly) != 0)
                        throw new IOException("UserData.json is read-only. Allow writes and try again.");
                    if (!unreadable)
                    {
                        try { File.Copy(_path, _path + ".bak", overwrite: true); }
                        catch (IOException) { }
                    }
                }
                var temp = _path + ".tmp";
                File.WriteAllBytes(temp, payload);
                // Recovery must keep the invalid bytes without touching a good rolling backup.
                // A check of an existing file may only replace it, never create it.
                if (unreadable || (seatCheck && _diskHash.Length > 0))
                {
                    var backup = unreadable ? _path + ".unreadable." + Guid.NewGuid().ToString("N") : null;
                    try { File.Replace(temp, _path, backup); }
                    finally { File.Delete(temp); }
                }
                else File.Move(temp, _path, overwrite: true);
                byte[] written;
                try { written = File.ReadAllBytes(_path); }
                catch (IOException) { continue; }
                var writtenHash = Hash(written);
                if (writtenHash != Hash(payload))
                    continue;
                _diskWriteTimeUtc = File.GetLastWriteTimeUtc(_path);
                _baseline = UserDataMerge.Clone(Data());
                _diskHash = writtenHash;
                ReadWarning = null;
                return merged;
            }
            throw new IOException("Could not verify the saved UserData.json.");
        }
        catch (UnauthorizedAccessException ex)
        {
            throw AccessDenied(ex);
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
        try
        {
            var bytes = File.ReadAllBytes(_path);
            var data = JsonSerializer.Deserialize<UserData>(bytes, AppJson.UserData) ?? throw new JsonException();
            Adopt(data, Hash(bytes));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the hash unknown so the next save must parse the file again.
            Adopt(new UserData(), "");
            ReadWarning = RecoveryMessage;
        }
    }

    private void OnDiskEvent(object? sender, FileSystemEventArgs e) => ScheduleReload();

    // A full event buffer can drop the rename that published the new file.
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
                // A failed merge must retry from the original pending edits.
                var pending = Data();
                try
                {
                    using var writer = LockFile();
                    wrote = WriteHoldingLock();
                }
                catch (IOException)
                {
                    AssignFrom(pending);
                    ScheduleReload();
                    return;
                }
                notify = true;
            }
        }
        if (wrote) DidChange?.Invoke();
        if (notify) ExternalEditApplied?.Invoke();
    }

    /// <summary>
    /// False on a transient read error. <paramref name="changed"/> is true when the SHA-256
    /// no longer matches the last load. A newer write time with the same hash is not a change.
    /// Only an explicit import with a recovery copy may replace <paramref name="unreadable"/> JSON.
    /// </summary>
    private bool TryReadDisk(out string hash, out UserData? data, out bool changed, out bool unreadable)
    {
        hash = "";
        data = null;
        changed = false;
        unreadable = false;
        if (!File.Exists(_path))
        {
            changed = _diskHash.Length > 0 || ReadWarning is not null;
            return true;
        }
        byte[] bytes;
        try { bytes = File.ReadAllBytes(_path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        hash = Hash(bytes);
        DateTime mtime;
        try { mtime = File.GetLastWriteTimeUtc(_path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { mtime = default; }
        if (hash == _diskHash)
        {
            if (mtime != _diskWriteTimeUtc) _diskWriteTimeUtc = mtime;
            return true;
        }
        changed = true;
        try { data = JsonSerializer.Deserialize<UserData>(bytes, AppJson.UserData) ?? throw new JsonException(); }
        catch (JsonException) { unreadable = true; }
        return true;
    }

    private void Adopt(UserData data, string hash)
    {
        AssignFrom(data);
        _baseline = UserDataMerge.Clone(data);
        _diskHash = hash;
        ReadWarning = null;
        try { _diskWriteTimeUtc = File.Exists(_path) ? File.GetLastWriteTimeUtc(_path) : default; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _diskWriteTimeUtc = default; }
    }

    private void AssignFrom(UserData data)
    {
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
