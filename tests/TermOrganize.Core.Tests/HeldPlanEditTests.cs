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

    /// <summary>One requirements pane: its selection and what the routing asked it to do.</summary>
    private sealed class Pane
    {
        public readonly PlanReference<DegreePlan> Plans;
        public readonly List<int> Repaints = [];
        public readonly List<string> Failures = [];
        public readonly List<string> Statuses = [];
        public int WindowRepaints;
        public bool Loaded = true;
        public bool CurrentView = true;

        public Pane(UserDataStore store, Guid selected)
        {
            Plans = new PlanReference<DegreePlan>(store.DegreePlan);
            Plans.Select(selected);
        }

        public Task Choose(AppSession session, Guid planId, int year, Task<(CatalogProgram?, ProgramRequirements?)> load) =>
            HeldPlanEdit.ChooseYearAsync(session, Plans, planId, () => load, (stored, _) => stored.CatalogYear = year,
                new YearChoiceView(() => Loaded, () => CurrentView, r => Repaints.Add(r.Year.StartYear),
                    () => WindowRepaints++, Failures.Add, Statuses.Add));
    }

    private static (CatalogProgram?, ProgramRequirements?) Found(int year)
    {
        var program = new CatalogProgram { Title = "Program", Path = "program/" };
        return (program, new ProgramRequirements { Year = new CatalogYear(year), Program = program });
    }

    private static TaskCompletionSource<(CatalogProgram?, ProgramRequirements?)> Request() => new();

    private static Task<(CatalogProgram?, ProgramRequirements?)> Offline() =>
        Task.FromException<(CatalogProgram?, ProgramRequirements?)>(new IOException("offline"));

    private (UserDataStore Store, AppSession Session, Guid First, Guid Second) TwoPlans()
    {
        var store = Store();
        var first = store.AddDegreePlan(new DegreePlan { Name = "First" });
        var second = store.AddDegreePlan(new DegreePlan { Name = "Second" });
        return (store, Session(store), first.Id, second.Id);
    }

    [Fact]
    public async Task AYearChoiceSavesAndRepaintsThePane()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        await pane.Choose(session, first, 2025, Task.FromResult(Found(2025)));
        Assert.Equal(2025, store.DegreePlan(first)!.CatalogYear);
        Assert.Equal(2025, Assert.Single(pane.Repaints));
        Assert.Equal(0, pane.WindowRepaints);
        Assert.Empty(pane.Failures);
        Assert.Empty(pane.Statuses);
    }

    [Fact]
    public async Task ARepaintOfTheSamePlanKeepsTheYearChoice()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        var request = Request();
        var pending = pane.Choose(session, first, 2025, request.Task);
        // A course edit repaints the pane for the same plan.
        pane.Plans.Select(first);
        pane.CurrentView = false;
        request.SetResult(Found(2025));
        await pending;
        Assert.Equal(2025, store.DegreePlan(first)!.CatalogYear);
        Assert.Single(pane.Repaints);
    }

    [Fact]
    public async Task AYearChoiceSavesToItsPlanAfterThePaneMovedOn()
    {
        var (store, session, first, second) = TwoPlans();
        var pane = new Pane(store, first);
        var request = Request();
        var pending = pane.Choose(session, first, 2025, request.Task);
        pane.Plans.Select(second);
        request.SetResult(Found(2025));
        await pending;
        Assert.Equal(2025, store.DegreePlan(first)!.CatalogYear);
        Assert.Null(store.DegreePlan(second)!.CatalogYear);
        Assert.Empty(pane.Repaints);
    }

    [Fact]
    public async Task AnOlderYearChoiceThatFinishesLastDoesNotSaveOverANewerOne()
    {
        var (store, session, first, _) = TwoPlans();
        var old = new Pane(store, first);
        var slow = Request();
        var pending = old.Choose(session, first, 2021, slow.Task);
        // The page is rebuilt and the new pane chooses another year.
        old.Loaded = false;
        var newer = new Pane(store, first);
        await newer.Choose(session, first, 2025, Task.FromResult(Found(2025)));
        slow.SetResult(Found(2021));
        await pending;
        Assert.Equal(2025, store.DegreePlan(first)!.CatalogYear);
        Assert.Equal(0, old.WindowRepaints);
        Assert.Empty(old.Repaints);
    }

    [Fact]
    public async Task ASaveFromARemovedPaneRepaintsTheWindow()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        var request = Request();
        var pending = pane.Choose(session, first, 2025, request.Task);
        pane.Loaded = false;
        request.SetResult(Found(2025));
        await pending;
        Assert.Equal(2025, store.DegreePlan(first)!.CatalogYear);
        Assert.Equal(1, pane.WindowRepaints);
        Assert.Empty(pane.Repaints);
    }

    [Fact]
    public async Task OpeningTheSetupFormDropsAPendingYearChoice()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        var request = Request();
        var pending = pane.Choose(session, first, 2025, request.Task);
        session.BeginYearChoice(first);
        request.SetResult(Found(2025));
        await pending;
        Assert.Null(store.DegreePlan(first)!.CatalogYear);
        Assert.Empty(pane.Repaints);
    }

    [Fact]
    public async Task AFailedRequestShowsItsFailureWhileThePaneShowsThePlan()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        await pane.Choose(session, first, 2025, Offline());
        Assert.Equal("offline", Assert.Single(pane.Failures));
        Assert.Empty(pane.Statuses);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AFailureThatCannotReplaceTheViewGoesToTheStatusLine(bool loaded, bool currentView)
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first) { Loaded = loaded, CurrentView = currentView };
        await pane.Choose(session, first, 2025, Offline());
        Assert.Empty(pane.Failures);
        Assert.Contains("offline", Assert.Single(pane.Statuses));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARequestThatEndsAfterThePaneMovedOnLeavesTheOtherPlanAlone(bool throws)
    {
        var (store, session, first, second) = TwoPlans();
        var pane = new Pane(store, first);
        var request = Request();
        var pending = pane.Choose(session, first, 2025, request.Task);
        pane.Plans.Select(second);
        if (throws) request.SetException(new IOException("offline"));
        else request.SetResult((null, null));
        await pending;
        Assert.Empty(pane.Failures);
        Assert.Empty(pane.Statuses);
    }

    [Fact]
    public async Task AProgramPageWithoutRequirementsShowsAMessage()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        await pane.Choose(session, first, 2025, Task.FromResult<(CatalogProgram?, ProgramRequirements?)>((null, null)));
        Assert.Equal(HeldPlanEdit.NoRequirementsMessage, Assert.Single(pane.Failures));
        Assert.Null(store.DegreePlan(first)!.CatalogYear);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARequestForADeletedPlanReportsTheDeletion(bool throws)
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        var request = Request();
        var pending = pane.Choose(session, first, 2025, request.Task);
        store.DeleteDegreePlan(first);
        if (throws) request.SetException(new IOException("offline"));
        else request.SetResult(Found(2025));
        await pending;
        Assert.Empty(pane.Failures);
        Assert.Equal(PlanReference<DegreePlan>.DeletedMessage, Assert.Single(pane.Statuses));
    }

    [Fact]
    public async Task ALateFailureFromAnAbandonedYearChoiceShowsNothing()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        var slow = Request();
        var pending = pane.Choose(session, first, 2021, slow.Task);
        await pane.Choose(session, first, 2025, Task.FromResult(Found(2025)));
        slow.SetException(new IOException("offline"));
        await pending;
        Assert.Empty(pane.Failures);
        Assert.Empty(pane.Statuses);
        Assert.Equal(2025, store.DegreePlan(first)!.CatalogYear);
    }

    [Fact]
    public async Task AYearChoiceThatCannotBeSavedDoesNotRepaint()
    {
        var (store, session, first, _) = TwoPlans();
        var pane = new Pane(store, first);
        Directory.CreateDirectory(store.FilePath + ".tmp");
        await pane.Choose(session, first, 2025, Task.FromResult(Found(2025)));
        Assert.Null(store.DegreePlan(first)!.CatalogYear);
        Assert.Empty(pane.Repaints);
        Assert.Contains("plan", session.SaveWarning);
        Directory.Delete(store.FilePath + ".tmp");
    }
}
