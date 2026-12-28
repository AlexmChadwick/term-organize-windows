// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Collections.Concurrent;
using System.Text.Json;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

/// <summary>
/// Resilience of the local store and the folder sync: corrupted files recover from the
/// rolling backup, concurrent writers never share a temp path, records are validated
/// before they are merged, and a locked file is retried instead of wedged or deleted.
/// </summary>
public class FolderSyncResilienceTests
{
    private static readonly DateTimeOffset Date = DateTimeOffset.FromUnixTimeSeconds(1_790_000_000);

    private static DegreePlan Degree(string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Program = "CS-B-CSCI-BSCS",
        CreatedAt = Date,
        UpdatedAt = Date,
    };

    private static SchedulePlan Plan(Guid id, string name, DateTimeOffset updatedAt) => new()
    {
        Id = id,
        Name = name,
        TermCode = "202710",
        CreatedAt = Date,
        UpdatedAt = updatedAt,
    };

    private static string TempPath() => Path.Combine(Path.GetTempPath(), "nto-resilience-" + Guid.NewGuid().ToString("N") + ".json");

    private static string TempDir() => Path.Combine(Path.GetTempPath(), "nto-resilience-" + Guid.NewGuid().ToString("N"));

    private static void Delete(string path)
    {
        if (File.Exists(path)) File.Delete(path);
        if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
        if (Directory.Exists(path + ".tmp")) Directory.Delete(path + ".tmp", recursive: true);
        foreach (var leftover in Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.tmp"))
            File.Delete(leftover);
    }

    private static string RecordPath(string folder, CloudSyncRecordType type, string recordName) =>
        Path.Combine(folder, type.ToString(), Uri.EscapeDataString(recordName) + ".json");

    private static string PlanRecordName(SchedulePlan plan) => plan.Id.ToString("D").ToUpperInvariant();

    private static void WriteRecordFile(string folder, CloudSyncRecordType type, string recordName, string content)
    {
        var path = RecordPath(folder, type, recordName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string RecordJson(string modifiedAt, string recordType, string recordName, string? payloadJson)
    {
        var payload = payloadJson is null ? "null" : payloadJson;
        return "{\"schemaVersion\":1"
            + ",\"modifiedAt\":" + JsonSerializer.Serialize(modifiedAt)
            + ",\"recordType\":" + JsonSerializer.Serialize(recordType)
            + ",\"recordName\":" + JsonSerializer.Serialize(recordName)
            + ",\"payload\":" + payload + "}";
    }

    // ---------- UserDataStore backup recovery ----------

    [Fact]
    public void CorruptMainFileLoadsFromBackup()
    {
        var path = TempPath();
        try
        {
            var store = new UserDataStore(path);
            store.AddDegreePlan(Degree("First"));
            store.AddDegreePlan(Degree("Second"));
            store.UpdateDegreePlan(store.DegreePlans[0].Id, plan => plan.Name = "First edited");
            store.UpdateDegreePlan(store.DegreePlans[1].Id, plan => plan.Name = "Second edited");
            // Four saves: the backup now holds the third generation.
            File.WriteAllText(path, "{ not json");

            var recovered = new UserDataStore(path);
            Assert.Equal(2, recovered.DegreePlans.Count);
            Assert.Contains(recovered.DegreePlans, plan => plan.Name == "First edited");
            Assert.Contains(recovered.DegreePlans, plan => plan.Name == "Second");
        }
        finally { Delete(path); }
    }

    [Fact]
    public void SaveAfterExternalCorruptionHealsMainFileFromMemory()
    {
        var path = TempPath();
        try
        {
            var store = new UserDataStore(path);
            store.AddDegreePlan(Degree("First"));
            store.AddDegreePlan(Degree("Second"));
            store.UpdateDegreePlan(store.DegreePlans[0].Id, plan => plan.Name = "First edited");
            store.UpdateDegreePlan(store.DegreePlans[1].Id, plan => plan.Name = "Second edited");
            File.WriteAllText(path, "{ not json");

            store.UpdateDegreePlan(store.DegreePlans[1].Id, plan => plan.Name = "Second edited again");

            var healed = new UserDataStore(path);
            Assert.Equal(2, healed.DegreePlans.Count);
            Assert.Contains(healed.DegreePlans, plan => plan.Name == "First edited");
            Assert.Contains(healed.DegreePlans, plan => plan.Name == "Second edited again");
            // The recovery save must not copy the corrupt bytes over the readable backup.
            var backup = new UserDataStore(path + ".bak");
            Assert.Equal(2, backup.DegreePlans.Count);
        }
        finally { Delete(path); }
    }

    [Fact]
    public void SaveRefusesToOverwriteCorruptFileWhenNoBackupExists()
    {
        var path = TempPath();
        try
        {
            var store = new UserDataStore(path);
            store.AddDegreePlan(Degree("First"));
            File.WriteAllText(path, "{ not json");
            var corrupt = File.ReadAllBytes(path);

            store.UpdateDegreePlan(store.DegreePlans[0].Id, plan => plan.Name = "Changed");

            Assert.Equal(corrupt, File.ReadAllBytes(path));
        }
        finally { Delete(path); }
    }

    [Fact]
    public void WatcherHealsCorruptMainFileFromMemory()
    {
        var path = TempPath();
        var store = new UserDataStore(path);
        try
        {
            store.AddDegreePlan(Degree("First"));
            store.AddDegreePlan(Degree("Second"));
            store.UpdateDegreePlan(store.DegreePlans[0].Id, plan => plan.Name = "First edited");
            store.WatchForExternalEdits(TimeSpan.FromMilliseconds(40));
            File.WriteAllText(path, "{ not json");

            // The watcher reload rewrites memory over the corrupt file. Until it does, a
            // fresh store only sees the older backup generation, so wait for the memory state.
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (new UserDataStore(path).DegreePlans.Any(plan => plan.Name == "First edited")) break;
                Thread.Sleep(50);
            }
            var reloaded = new UserDataStore(path);
            Assert.Equal(2, reloaded.DegreePlans.Count);
            Assert.Contains(reloaded.DegreePlans, plan => plan.Name == "First edited");
        }
        finally
        {
            store.StopWatching();
            Delete(path);
        }
    }

    [Fact]
    public void SaveSucceedsWhenLegacyTempPathIsOccupied()
    {
        var path = TempPath();
        try
        {
            var store = new UserDataStore(path);
            store.AddDegreePlan(Degree("First"));
            // A stale temp path from an older build or another writer must not break saves.
            Directory.CreateDirectory(path + ".tmp");

            store.AddDegreePlan(Degree("Second"));

            Assert.Equal(2, new UserDataStore(path).DegreePlans.Count);
        }
        finally { Delete(path); }
    }

    [Fact]
    public async Task ConcurrentStoresConvergeWithoutErrors()
    {
        var path = TempPath();
        try
        {
            var a = new UserDataStore(path);
            var b = new UserDataStore(path);
            var errors = new ConcurrentQueue<Exception>();
            void Edit(UserDataStore store, string prefix)
            {
                for (var i = 0; i < 10; i++)
                {
                    try { store.AddDegreePlan(Degree(prefix + i)); }
                    catch (Exception ex) { errors.Enqueue(ex); }
                }
            }
            await Task.WhenAll(Task.Run(() => Edit(a, "A")), Task.Run(() => Edit(b, "B")));
            // Final sequential saves fold both memories into one file.
            a.AddDegreePlan(Degree("A-final"));
            b.AddDegreePlan(Degree("B-final"));

            Assert.True(errors.IsEmpty, string.Join("; ", errors.Select(error => error.GetType().Name + ": " + error.Message)));
            var final = new UserDataStore(path);
            Assert.Contains(final.DegreePlans, plan => plan.Name.StartsWith("A", StringComparison.Ordinal));
            Assert.Contains(final.DegreePlans, plan => plan.Name.StartsWith("B", StringComparison.Ordinal));
        }
        finally { Delete(path); }
    }

    // ---------- Folder sync record validation ----------

    [Fact]
    public void MalformedRecordFilesDoNotCrashSyncOrGetApplied()
    {
        var folder = TempDir();
        var metaPath = TempPath();
        try
        {
            var local = Plan(Guid.NewGuid(), "Local", Date);
            var data = new UserData { Plans = [local] };
            WriteRecordFile(folder, CloudSyncRecordType.SchedulePlan, "array-root", "[1,2,3]");
            WriteRecordFile(folder, CloudSyncRecordType.SchedulePlan, "number-type",
                "{\"schemaVersion\":1,\"recordType\":5,\"recordName\":\"number-type\",\"payload\":null}");
            WriteRecordFile(folder, CloudSyncRecordType.SchedulePlan, "string-schema",
                "{\"schemaVersion\":\"99\",\"recordType\":\"SchedulePlan\",\"recordName\":\"string-schema\",\"payload\":null}");
            WriteRecordFile(folder, CloudSyncRecordType.SchedulePlan, "newer-schema",
                "{\"schemaVersion\":99,\"recordType\":\"SchedulePlan\",\"recordName\":\"newer-schema\",\"payload\":null}");
            var before = Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories)
                .ToDictionary(file => file, File.ReadAllBytes);

            var updated = CloudSyncFolder.Synchronize(folder, data, metaPath, Date);

            Assert.Contains(updated.Plans, plan => plan.Name == "Local");
            Assert.Single(updated.Plans);
            foreach (var (file, bytes) in before)
                Assert.Equal(bytes, File.ReadAllBytes(file));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Delete(metaPath);
        }
    }

    [Fact]
    public void RecordWithBadModifiedAtStillMergesAndHeals()
    {
        var folder = TempDir();
        var metaPath = TempPath();
        try
        {
            var id = Guid.NewGuid();
            var local = Plan(id, "Local", Date);
            var remote = Plan(id, "Remote", Date.AddDays(-1));
            var recordName = PlanRecordName(local);
            WriteRecordFile(folder, CloudSyncRecordType.SchedulePlan, recordName,
                RecordJson("not-a-date", "SchedulePlan", recordName, JsonSerializer.Serialize(remote, AppJson.UserData)));
            var metadata = new CloudSyncMetadata();

            var updated = CloudSyncFolder.Synchronize(folder, new UserData { Plans = [local] }, metadata, Date);

            // The unreadable timestamp must not wedge the record: the newer local copy wins
            // and the file is rewritten with a timestamp this build can parse.
            Assert.Equal("Local", Assert.Single(updated.Plans).Name);
            var key = new CloudSyncKey(CloudSyncRecordType.SchedulePlan, recordName);
            Assert.False(metadata.Records[key].IsServerCopyUnreadable);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(RecordPath(folder, CloudSyncRecordType.SchedulePlan, recordName)));
            var root = doc.RootElement;
            Assert.True(root.TryGetProperty("modifiedAt", out var modifiedEl)
                && DateTimeOffset.TryParse(modifiedEl.GetString(), out _));
            Assert.Equal("Local", root.GetProperty("payload").GetProperty("name").GetString());
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Delete(metaPath);
        }
    }

    [Fact]
    public void RecordWhoseContentContradictsItsLocationIsLeftAlone()
    {
        var folder = TempDir();
        var metaPath = TempPath();
        try
        {
            var id = Guid.NewGuid();
            var recordName = id.ToString("D").ToUpperInvariant();
            var degree = new DegreePlan { Id = id, Name = "Injected", CreatedAt = Date, UpdatedAt = Date };
            // A file in the SchedulePlan directory claiming to be a DegreePlan record.
            WriteRecordFile(folder, CloudSyncRecordType.SchedulePlan, recordName,
                RecordJson(Date.ToString("o"), "DegreePlan", recordName, JsonSerializer.Serialize(degree, AppJson.UserData)));
            var path = RecordPath(folder, CloudSyncRecordType.SchedulePlan, recordName);
            var before = File.ReadAllBytes(path);

            var updated = CloudSyncFolder.Synchronize(folder, new UserData(), metaPath, Date);

            Assert.Empty(updated.DegreePlans);
            Assert.Empty(updated.Plans);
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.False(Directory.Exists(Path.Combine(folder, "DegreePlan")));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Delete(metaPath);
        }
    }

    [Fact]
    public void LockedRecordFileIsRetriedNotWedgedOrDeleted()
    {
        var folder = TempDir();
        var metaPath = TempPath();
        try
        {
            var plan = Plan(Guid.NewGuid(), "Mine", Date);
            var data = new UserData { Plans = [plan] };
            var metadata = new CloudSyncMetadata();
            CloudSyncFolder.Synchronize(folder, data, metadata, Date);
            var key = new CloudSyncKey(CloudSyncRecordType.SchedulePlan, PlanRecordName(plan));
            var recordPath = RecordPath(folder, CloudSyncRecordType.SchedulePlan, PlanRecordName(plan));
            Assert.True(File.Exists(recordPath));

            using (var hold = new FileStream(recordPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var updated = CloudSyncFolder.Synchronize(folder, data, metadata, Date.AddSeconds(10));
                Assert.Contains(updated.Plans, item => item.Id == plan.Id);
                Assert.False(metadata.Records[key].IsServerCopyUnreadable);
                Assert.True(File.Exists(recordPath));
            }

            var after = CloudSyncFolder.Synchronize(folder, data, metadata, Date.AddSeconds(20));
            Assert.Contains(after.Plans, item => item.Id == plan.Id);
            Assert.False(metadata.Records[key].IsServerCopyUnreadable);
            Assert.True(File.Exists(recordPath));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Delete(metaPath);
        }
    }

    [Fact]
    public void CorruptMetadataRecoversFromBackup()
    {
        var metaPath = TempPath();
        try
        {
            CloudSyncFolder.SaveMetadata(new CloudSyncMetadata { AccountRecordName = "first" }, metaPath);
            CloudSyncFolder.SaveMetadata(new CloudSyncMetadata { AccountRecordName = "second" }, metaPath);
            Assert.True(File.Exists(metaPath + ".bak"));
            File.WriteAllText(metaPath, "{ not json");

            var loaded = CloudSyncFolder.LoadMetadata(metaPath);

            Assert.Equal("first", loaded.AccountRecordName);
        }
        finally { Delete(metaPath); }
    }

    [Fact]
    public void SyncSucceedsWhenLegacyTempPathsAreOccupied()
    {
        var folder = TempDir();
        var metaPath = TempPath();
        try
        {
            var plan = Plan(Guid.NewGuid(), "First", Date);
            var data = new UserData { Plans = [plan] };
            CloudSyncFolder.Synchronize(folder, data, metaPath, Date);
            var recordPath = RecordPath(folder, CloudSyncRecordType.SchedulePlan, PlanRecordName(plan));
            Directory.CreateDirectory(recordPath + ".tmp");
            Directory.CreateDirectory(metaPath + ".tmp");

            data.Plans[0].Name = "Renamed";
            data.Plans[0].UpdatedAt = Date.AddSeconds(5);
            var updated = CloudSyncFolder.Synchronize(folder, data, metaPath, Date.AddSeconds(10));

            Assert.Equal("Renamed", Assert.Single(updated.Plans).Name);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(recordPath));
            Assert.Equal("Renamed", doc.RootElement.GetProperty("payload").GetProperty("name").GetString());
            Assert.Equal(Date.AddSeconds(10), CloudSyncFolder.LoadMetadata(metaPath).LastSyncDate);
            Assert.Empty(Directory.EnumerateFiles(folder, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            Delete(metaPath);
        }
    }
}
