// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize;

/// <summary>The outcome of an edit that waited on a dialog or a catalog request.</summary>
internal readonly record struct HeldEditOutcome(bool Continue, string? Status);

/// <summary>
/// The save and failure routing for an edit that waits on a dialog or a catalog request.
/// The plan is held by id through <see cref="PlanReference{T}"/>, so a plan deleted during
/// the wait is reported to the status line instead of dropping the edit silently. A pane
/// that moved to another plan is neither repainted nor shown the first plan's failure, and
/// a request that a newer year change or view superseded paints no failure over it.
/// </summary>
internal static class HeldPlanEdit
{
    /// <summary>
    /// Saves <paramref name="edit"/> to the degree plan the wait started on. Status carries
    /// the message for the status line when that plan was deleted during the wait. Continue
    /// is false when the pane must stop, which is also the case when the save itself failed
    /// or the pane moved to another plan.
    /// </summary>
    public static HeldEditOutcome SaveDegreePlan(AppSession session, PlanReference<DegreePlan> plans, Guid? planId, Action<DegreePlan> edit)
    {
        if (planId is not Guid id)
            return new HeldEditOutcome(false, PlanReference<DegreePlan>.DeletedMessage);
        if (!session.TryUpdateDegreePlan(id, edit))
            return new HeldEditOutcome(false, null);
        return new HeldEditOutcome(plans.Current?.Id == id, null);
    }

    /// <summary>
    /// Runs an edit that can fail after an await, such as the catalog request a year change
    /// makes. The failure reaches <paramref name="showFailure"/> only while the pane still
    /// shows the plan the edit started on and <paramref name="isCurrent"/> still holds, so a
    /// pane that moved on, or a request that a newer year change or view superseded, drops it
    /// instead of painting a stale failure over a newer audit or the setup form. When the
    /// plan no longer exists, the deleted plan message goes to <paramref name="showStatus"/>
    /// instead of dropping the failure silently.
    /// </summary>
    public static async Task RunWhileShowing(Func<Task> edit, PlanReference<DegreePlan> plans, Guid planId, Func<bool> isCurrent, Action<string> showFailure, Action<string> showStatus)
    {
        try
        {
            await edit();
        }
        catch (Exception ex)
        {
            if (!plans.Exists(planId))
            {
                showStatus(PlanReference<DegreePlan>.DeletedMessage);
                return;
            }
            if (plans.Current?.Id == planId && isCurrent()) showFailure(ex.Message);
        }
    }
}
