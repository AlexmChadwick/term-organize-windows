// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public sealed class HeldPlanEditTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private UserDataStore Store() => new(Path.Combine(_root, "UserData.json"));

    private static AppSession Session(UserDataStore store) =>
        new(store, (_, _, _) => throw new InvalidOperationException());

    [Fact]
    public async Task ASaveAfterAWaitReportsAPlanDeletedDuringTheWait()
    {
        var store = Store();
        var session = Session(store);
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        var dialog = new TaskCompletionSource<bool>();
        var held = reference.HoldAsync(dialog.Task);
        // Another process deletes the plan while the dialog is open, and the watcher reloads.
        new UserDataStore(store.FilePath).DeleteDegreePlan(degree.Id);
        store.UpdatePreferences(p => p.CourseDivision = CourseDivision.All);
        Assert.Null(reference.Current);
        dialog.SetResult(true);
        var (planId, _) = await held;
        var outcome = HeldPlanEdit.SaveDegreePlan(session, reference, planId, plan => plan.Name = "Changed");
        Assert.False(outcome.Continue);
        Assert.Equal(PlanReference<DegreePlan>.DeletedMessage, outcome.Status);
        Assert.Null(store.DegreePlan(degree.Id));
    }

    [Fact]
    public async Task ASaveAfterAWaitKeepsThePlanItStartedOn()
    {
        var store = Store();
        var session = Session(store);
        var first = store.AddDegreePlan(new DegreePlan { Name = "First" });
        var second = store.AddDegreePlan(new DegreePlan { Name = "Second" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(first.Id);
        var dialog = new TaskCompletionSource<bool>();
        var held = reference.HoldAsync(dialog.Task);
        // The user opens another plan while the dialog is still open.
        reference.Select(second.Id);
        dialog.SetResult(true);
        var (planId, _) = await held;
        Assert.Equal(first.Id, planId);
        var outcome = HeldPlanEdit.SaveDegreePlan(session, reference, planId, plan => plan.Name = "Changed");
        Assert.Null(outcome.Status);
        Assert.False(outcome.Continue);
        Assert.Equal("Changed", store.DegreePlan(first.Id)!.Name);
        Assert.Equal("Second", store.DegreePlan(second.Id)!.Name);
    }

    [Fact]
    public async Task ASaveAfterAWaitRepaintsWhenThePaneStillShowsThePlan()
    {
        var store = Store();
        var session = Session(store);
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        var dialog = new TaskCompletionSource<bool>();
        var held = reference.HoldAsync(dialog.Task);
        dialog.SetResult(true);
        var (planId, _) = await held;
        var outcome = HeldPlanEdit.SaveDegreePlan(session, reference, planId, plan => plan.Name = "Changed");
        Assert.True(outcome.Continue);
        Assert.Null(outcome.Status);
        Assert.Equal("Changed", store.DegreePlan(degree.Id)!.Name);
    }

    [Fact]
    public void ASaveAfterAWaitStopsWhenTheSaveFails()
    {
        var store = Store();
        var session = Session(store);
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        // A directory at the temp file path blocks the write, so the save fails and rolls back.
        Directory.CreateDirectory(store.FilePath + ".tmp");
        var outcome = HeldPlanEdit.SaveDegreePlan(session, reference, degree.Id, plan => plan.Name = "Changed");
        Assert.False(outcome.Continue);
        Assert.Null(outcome.Status);
        Assert.Equal("Original", store.DegreePlan(degree.Id)!.Name);
        Assert.Contains("plan", session.SaveWarning);
        Directory.Delete(store.FilePath + ".tmp");
    }

    [Fact]
    public async Task AFailedEditShowsItsFailureWhileThePaneStillShowsThePlan()
    {
        var store = Store();
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        var shown = new List<string>();
        var statuses = new List<string>();
        await HeldPlanEdit.RunWhileShowing(() => throw new IOException("offline"), reference, degree.Id, () => true, shown.Add, statuses.Add);
        Assert.Equal("offline", Assert.Single(shown));
        Assert.Empty(statuses);
    }

    [Fact]
    public async Task AFailedEditIsDroppedWhenThePaneShowsAnotherPlan()
    {
        var store = Store();
        var first = store.AddDegreePlan(new DegreePlan { Name = "First" });
        var second = store.AddDegreePlan(new DegreePlan { Name = "Second" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(first.Id);
        reference.Select(second.Id);
        var shown = new List<string>();
        var statuses = new List<string>();
        await HeldPlanEdit.RunWhileShowing(() => throw new IOException("offline"), reference, first.Id, () => true, shown.Add, statuses.Add);
        Assert.Empty(shown);
        Assert.Empty(statuses);
    }

    [Fact]
    public async Task AFailedEditReportsAPlanDeletedDuringTheWait()
    {
        var store = Store();
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        new UserDataStore(store.FilePath).DeleteDegreePlan(degree.Id);
        store.UpdatePreferences(p => p.CourseDivision = CourseDivision.All);
        Assert.Null(reference.Current);
        var shown = new List<string>();
        var statuses = new List<string>();
        await HeldPlanEdit.RunWhileShowing(() => throw new IOException("offline"), reference, degree.Id, () => true, shown.Add, statuses.Add);
        Assert.Empty(shown);
        Assert.Equal(PlanReference<DegreePlan>.DeletedMessage, Assert.Single(statuses));
    }

    [Fact]
    public async Task ALateFailureFromAnAbandonedYearChangeShowsNothing()
    {
        var store = Store();
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        var shown = new List<string>();
        var statuses = new List<string>();
        var generation = 1;
        // The first year change is still waiting when a second one starts on the same plan.
        var slow = new TaskCompletionSource();
        var first = HeldPlanEdit.RunWhileShowing(() => slow.Task, reference, degree.Id, () => generation == 1, shown.Add, statuses.Add);
        generation = 2;
        await HeldPlanEdit.RunWhileShowing(() => Task.CompletedTask, reference, degree.Id, () => generation == 2, shown.Add, statuses.Add);
        // The abandoned request now fails late. The newer audit stays and no status is set.
        slow.SetException(new IOException("offline"));
        await first;
        Assert.Empty(shown);
        Assert.Empty(statuses);
    }

    [Fact]
    public async Task ASuccessfulEditShowsNoFailure()
    {
        var store = Store();
        var degree = store.AddDegreePlan(new DegreePlan { Name = "Original" });
        var reference = new PlanReference<DegreePlan>(store.DegreePlan);
        reference.Select(degree.Id);
        var shown = new List<string>();
        var statuses = new List<string>();
        var ran = false;
        await HeldPlanEdit.RunWhileShowing(() =>
        {
            ran = true;
            return Task.CompletedTask;
        }, reference, degree.Id, () => true, shown.Add, statuses.Add);
        Assert.True(ran);
        Assert.Empty(shown);
        Assert.Empty(statuses);
    }
}
