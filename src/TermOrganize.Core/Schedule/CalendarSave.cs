// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>An open system calendar that commits one dated appointment at a time.</summary>
public interface IScheduleCalendarStore
{
    Task SaveAsync(ScheduleExportEvent appointment);
}

/// <summary>What happened, and the events that were not confirmed. Only those are safe to import from a file.</summary>
public sealed record ScheduleCalendarSave(ScheduleCalendarOutcome Outcome, IReadOnlyList<ScheduleExportEvent> Outstanding)
{
    public string Message => Outcome switch
    {
        ScheduleCalendarOutcome.Added { Count: 0 } => "These appointments were already added to the Term Organize calendar.",
        ScheduleCalendarOutcome.Added added =>
            $"Added {ScheduleExportReview.Count(added.Count, "appointment")} to the Term Organize calendar.",
        ScheduleCalendarOutcome.Partial partial =>
            $"Added {partial.Confirmed} of {ScheduleExportReview.Count(partial.Total, "appointment")}, then Windows Calendar stopped ({partial.Message}). The rest were not confirmed.",
        ScheduleCalendarOutcome.Denied => "Windows did not allow calendar access. Nothing was added.",
        ScheduleCalendarOutcome.Failed failed => $"Windows Calendar did not take the appointments ({failed.Message}). None were confirmed.",
        ScheduleCalendarOutcome.Busy => "Appointments are still being added. Wait for that to finish.",
        _ => ScheduleExportException.NothingToExport.Message,
    };
}

/// <summary>
/// Adds a schedule to a calendar that has no transaction. One batch runs at a time. After a partial
/// failure, the confirmed appointments are remembered so another attempt adds only the rest.
/// </summary>
public sealed class ScheduleCalendarSaver
{
    private readonly HashSet<ScheduleExportEvent> _confirmed = [];
    private int _saving;

    public bool IsSaving => Volatile.Read(ref _saving) != 0;

    /// <summary>Raised when a batch starts and when it ends.</summary>
    public event Action? SavingChanged;

    public async Task<ScheduleCalendarSave> AddAsync(
        IReadOnlyList<ScheduleExportEvent> events, Func<Task<IScheduleCalendarStore>> open)
    {
        if (Interlocked.Exchange(ref _saving, 1) != 0)
            return new ScheduleCalendarSave(new ScheduleCalendarOutcome.Busy(), []);
        try
        {
            SavingChanged?.Invoke();
            return await SaveAsync(events, open);
        }
        finally
        {
            Volatile.Write(ref _saving, 0);
            SavingChanged?.Invoke();
        }
    }

    private async Task<ScheduleCalendarSave> SaveAsync(
        IReadOnlyList<ScheduleExportEvent> events, Func<Task<IScheduleCalendarStore>> open)
    {
        var all = events.SelectMany(item => item.Occurrences()).ToList();
        if (all.Count == 0) return new ScheduleCalendarSave(new ScheduleCalendarOutcome.NothingToAdd(), []);
        var added = 0;
        try
        {
            var pending = all.Where(item => !_confirmed.Contains(item)).ToList();
            if (pending.Count > 0)
            {
                var store = await open();
                foreach (var item in pending)
                {
                    await store.SaveAsync(item);
                    _confirmed.Add(item);
                    added++;
                }
            }
        }
        catch (Exception ex)
        {
            var outstanding = Outstanding(events);
            var confirmed = all.Count(_confirmed.Contains);
            ScheduleCalendarOutcome outcome = confirmed > 0
                ? new ScheduleCalendarOutcome.Partial(confirmed, all.Count, ex.Message)
                : ex is UnauthorizedAccessException
                    ? new ScheduleCalendarOutcome.Denied()
                    : new ScheduleCalendarOutcome.Failed(ex.Message);
            return new ScheduleCalendarSave(outcome, outstanding);
        }
        // The batch is complete. Adding it again later is a deliberate second copy.
        _confirmed.ExceptWith(all);
        return new ScheduleCalendarSave(new ScheduleCalendarOutcome.Added(added), []);
    }

    /// <summary>An untouched series stays one weekly event. A series that was cut short becomes its missing dates.</summary>
    private List<ScheduleExportEvent> Outstanding(IReadOnlyList<ScheduleExportEvent> events)
    {
        var result = new List<ScheduleExportEvent>();
        foreach (var item in events)
        {
            var dates = item.Occurrences();
            var missing = dates.Where(date => !_confirmed.Contains(date)).ToList();
            if (missing.Count == 0) continue;
            if (missing.Count == dates.Count) result.Add(item);
            else result.AddRange(missing);
        }
        return result;
    }
}
