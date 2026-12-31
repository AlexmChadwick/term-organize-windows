// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class UserDataMergeTests
{
    [Fact]
    public void AContendedImportCanBeRetriedWithoutAddingTwoPlans()
    {
        var path = TempFile();
        try
        {
            var store = new UserDataStore(path);
            var changes = 0;
            store.DidChange = () => changes++;
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<IOException>(() => store.AddDegreePlan(new DegreePlan { Name = "Audit" }));
            Assert.Empty(store.DegreePlans);
            Assert.False(File.Exists(path));
            Assert.Equal(0, changes);

            var retry = store.AddDegreePlan(new DegreePlan { Name = "Audit" });
            Assert.True(retry.IsPrimary);
            Assert.Equal(retry.Id, Assert.Single(new UserDataStore(path).DegreePlans).Id);
            Assert.Equal(1, changes);
        }
        finally { Delete(path); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AContendedBookmarkKeepsItsStateUntilRetry(bool saved)
    {
        var path = TempFile();
        try
        {
            var store = new UserDataStore(path);
            var key = new CourseKey("CS", "3000");
            if (saved) store.ToggleSaved(key, "202710");
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<IOException>(() => store.ToggleSaved(key, "202710"));
            Assert.Equal(saved, store.IsSaved(key, "202710"));
            Assert.Equal(saved, new UserDataStore(path).IsSaved(key, "202710"));
            store.ToggleSaved(key, "202710");
            Assert.Equal(!saved, new UserDataStore(path).IsSaved(key, "202710"));
        }
        finally { Delete(path); }
    }

    [Fact]
    public void AFailedWriteRestoresNestedEditsAndSkipsNotifications()
    {
        var path = TempFile();
        try
        {
            var store = new UserDataStore(path);
            var schedule = store.CreatePlan("Week", "202710");
            var degree = store.AddDegreePlan(new DegreePlan { Name = "Audit" });
            var before = UserDataMerge.Canonical(store.Data());
            var changes = 0;
            store.DidChange = store.OnPlansChanged = () => changes++;
            Directory.CreateDirectory(path + ".tmp");
            void Fails(Action edit)
            {
                Assert.Throws<IOException>(edit);
                Assert.Equal(before, UserDataMerge.Canonical(store.Data()));
                Assert.Equal(before, UserDataMerge.Canonical(new UserDataStore(path).Data()));
                Assert.Equal(0, changes);
            }
            Fails(() => store.UpdatePlan(schedule.Id, plan => plan.SelectedCRNs.Add("12345")));
            Fails(() => store.UpdateDegreePlan(degree.Id, plan => plan.Terms.Add(new DegreePlanTerm())));
            Fails(() => store.AddDegreePlan(new DegreePlan { Name = "Other", IsPrimary = true }));
            Fails(() => store.ReplacePreferences(new AppPreferences { PreferredCampus = "Boston" }));
            Fails(() => store.RecordView(new CourseKey("CS", "3000"), "202710"));
            Fails(() => store.RecordSearch("CS"));
            Fails(() => store.Apply(new UserData(), remote: false));
            Fails(() => store.ResetAll());
            Directory.Delete(path + ".tmp");
            store.UpdateDegreePlan(degree.Id, plan => plan.Name = "Updated");
            Assert.Equal(2, Assert.Single(new UserDataStore(path).DegreePlans).Revision);
            Assert.Equal(1, changes);
        }
        finally { Delete(path); }
    }

    [Fact]
    public void AnUnreadableFileIsPreservedEvenWhenItWasInvalidAtStartup()
    {
        var path = TempFile();
        try
        {
            File.WriteAllText(path, "{");
            var store = new UserDataStore(path);
            Assert.Throws<IOException>(() => store.CreatePlan("Week", "202710"));
            Assert.Empty(store.Plans);
            Assert.Equal("{", File.ReadAllText(path));
        }
        finally { Delete(path); }
    }

    [Fact]
    public void DifferentPlansMergeAndTheSamePlanIsCopied()
    {
        var path = TempFile();
        try
        {
            var app = new UserDataStore(path);
            var mine = app.AddDegreePlan(new DegreePlan { Name = "Mine" });
            var shared = app.AddDegreePlan(new DegreePlan { Name = "Shared" });
            var schedule = app.CreatePlan("Week", "202710");

            var mcp = new UserDataStore(path);
            mcp.AddDegreePlan(new DegreePlan { Name = "From MCP" });
            mcp.UpdateDegreePlan(shared.Id, plan => plan.Name = "Shared from MCP");
            mcp.CreatePlan("Other week", "202730");

            app.DegreePlan(mine.Id)!.Name = "Mine renamed";
            app.DegreePlan(shared.Id)!.Name = "Shared from app";
            app.Plan(schedule.Id)!.Name = "Week from app";
            app.FlushNow();

            var saved = new UserDataStore(path);
            Assert.Equal("Mine renamed", saved.DegreePlan(mine.Id)!.Name);
            Assert.Contains(saved.DegreePlans, plan => plan.Name == "From MCP");
            Assert.Equal("Shared from MCP", saved.DegreePlan(shared.Id)!.Name);
            Assert.Contains(saved.DegreePlans, plan => plan.Name == "Shared from app (edited in app)" && plan.Id != shared.Id && !plan.IsPrimary);
            Assert.Equal("Week from app", saved.Plan(schedule.Id)!.Name);
            Assert.Contains(saved.Plans, plan => plan.Name == "Other week");
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void ScheduleEditedOnBothSidesKeepsTheDiskCopy()
    {
        var path = TempFile();
        try
        {
            var app = new UserDataStore(path);
            var schedule = app.CreatePlan("Week", "202710");
            var mcp = new UserDataStore(path);
            mcp.UpdatePlan(schedule.Id, plan => plan.Name = "Week from MCP");
            app.UpdatePlan(schedule.Id, plan => plan.Name = "Week from app");

            var saved = new UserDataStore(path);
            Assert.Equal("Week from MCP", saved.Plan(schedule.Id)!.Name);
            Assert.Contains(saved.Plans, plan => plan.Name == "Week from app (edited in app)" && !plan.IsPrimary);
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void UntouchedSaveDoesNotForkAndAnOutsideDeleteIsKept()
    {
        var path = TempFile();
        try
        {
            var app = new UserDataStore(path);
            var kept = app.AddDegreePlan(new DegreePlan { Name = "Kept" });
            var dropped = app.AddDegreePlan(new DegreePlan { Name = "Dropped" });
            app.UpdateDegreePlan(kept.Id, plan => plan.Program = "CS");
            var before = new UserDataStore(path);
            Assert.Equal(2, before.DegreePlans.Count);
            Assert.DoesNotContain(before.DegreePlans, plan => plan.Name.Contains("edited in app", StringComparison.Ordinal));

            var mcp = new UserDataStore(path);
            mcp.DeleteDegreePlan(dropped.Id);
            app.ReplacePreferences(new AppPreferences { PreferredCampus = "Boston" });

            var saved = new UserDataStore(path);
            Assert.Equal("Boston", saved.Preferences.PreferredCampus);
            Assert.Null(saved.DegreePlan(dropped.Id));
            Assert.Equal("Kept", saved.DegreePlan(kept.Id)!.Name);
            Assert.DoesNotContain(saved.DegreePlans, plan => plan.Name.Contains("edited in app", StringComparison.Ordinal));
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void AppEditOfADeletedPlanIsSavedAsACopy()
    {
        var path = TempFile();
        try
        {
            var app = new UserDataStore(path);
            var plan = app.AddDegreePlan(new DegreePlan { Name = "Shared" });
            var mcp = new UserDataStore(path);
            mcp.DeleteDegreePlan(plan.Id);
            app.UpdateDegreePlan(plan.Id, stored => stored.Name = "Still editing");

            var saved = new UserDataStore(path);
            Assert.Null(saved.DegreePlan(plan.Id));
            Assert.Contains(saved.DegreePlans, item => item.Name == "Still editing (edited in app)");
        }
        finally
        {
            Delete(path);
        }
    }

    [Fact]
    public void ExportToTheActiveFileMergesPendingChangesUnderTheWriterLock()
    {
        var path = TempFile();
        try
        {
            var app = new UserDataStore(path);
            new UserDataStore(path).CreatePlan("From MCP", "202710");
            using (new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<IOException>(() => app.ExportTo(path));
            app.ExportTo(path);
            Assert.Equal("From MCP", Assert.Single(new UserDataStore(path).Plans).Name);
        }
        finally { Delete(path); }
    }

    [Fact]
    public async Task WatcherRetriesADeniedMergeWithoutDuplicatingThePendingEdit()
    {
        var path = TempFile();
        var app = new UserDataStore(path);
        try
        {
            var plan = app.CreatePlan("Week", "202710");
            plan.Name = "Local";
            new UserDataStore(path).UpdatePlan(plan.Id, copy => copy.Name = "Outside");
            File.Delete(path + ".bak");
            Directory.CreateDirectory(path + ".tmp");
            var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            app.ExternalEditApplied += () => seen.TrySetResult();
            app.WatchForExternalEdits(TimeSpan.FromMilliseconds(40));
            // The backup is made immediately before the denied temp-file write.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (!File.Exists(path + ".bak") || app.Plans.Count != 1)
                await Task.Delay(20, timeout.Token);
            Assert.Equal("Local", Assert.Single(app.Plans).Name);
            Assert.False(seen.Task.IsCompleted);
            Directory.Delete(path + ".tmp");
            await seen.Task.WaitAsync(timeout.Token);
            Assert.Equal(["Outside", "Local (edited in app)"], new UserDataStore(path).Plans.Select(p => p.Name));
        }
        finally
        {
            app.StopWatching();
            Delete(path);
        }
    }

    [Fact]
    public async Task WatcherClearsTheStoreOnDeletion()
    {
        var path = TempFile();
        var app = new UserDataStore(path);
        app.CreatePlan("Week", "202710");
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.ExternalEditApplied += () => seen.TrySetResult();
        app.WatchForExternalEdits(TimeSpan.FromMilliseconds(40));
        try
        {
            File.Delete(path);
            await seen.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Empty(app.Plans);
            Assert.False(File.Exists(path));
        }
        finally
        {
            app.StopWatching();
            Delete(path);
        }
    }

    [Fact]
    public async Task WatcherCatchesAnEditBeforeSubscriptionAfterAReadLockIsReleased()
    {
        var path = TempFile();
        var app = new UserDataStore(path);
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.ExternalEditApplied += () => seen.TrySetResult();
        try
        {
            new UserDataStore(path).CreatePlan("Week", "202710");
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                app.WatchForExternalEdits(TimeSpan.FromMilliseconds(40));
                await Task.Delay(200);
                Assert.False(seen.Task.IsCompleted);
            }
            await seen.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Week", Assert.Single(app.Plans).Name);
        }
        finally
        {
            app.StopWatching();
            Delete(path);
        }
    }

    [Fact]
    public async Task WatcherReloadsAnOutsideWrite()
    {
        var path = TempFile();
        var app = new UserDataStore(path);
        var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.ExternalEditApplied += () => seen.TrySetResult();
        app.WatchForExternalEdits(TimeSpan.FromMilliseconds(40));
        try
        {
            var mcp = new UserDataStore(path);
            mcp.AddDegreePlan(new DegreePlan { Name = "From MCP" });
            var finished = await Task.WhenAny(seen.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.Same(seen.Task, finished);
            Assert.Contains(app.DegreePlans, plan => plan.Name == "From MCP");

            // The initial catch-up read is complete. A later rename must also reach the watcher.
            seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mcp.CreatePlan("Later edit", "202710");
            await seen.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Later edit", Assert.Single(app.Plans).Name);
        }
        finally
        {
            app.StopWatching();
            Delete(path);
        }
    }

    private static string TempFile() => Path.Combine(Directory.CreateTempSubdirectory().FullName, "UserData.json");

    private static void Delete(string path)
    {
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
    }
}
