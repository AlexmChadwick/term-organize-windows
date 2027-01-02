// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize;

/// <summary>The outcome of an edit that waited on a dialog or a catalog request.</summary>
internal readonly record struct HeldEditOutcome(bool Continue, string? Status);

/// <summary>
/// The pane that made a catalog year choice. <see cref="IsLoaded"/> is false once a rebuild
/// or navigation removed it, and <see cref="IsCurrentView"/> is false once it painted over
/// the view the choice was made in.
/// </summary>
internal sealed record YearChoiceView(
    Func<bool> IsLoaded,
    Func<bool> IsCurrentView,
    Action<ProgramRequirements> Repaint,
    Action RepaintWindow,
    Action<string> ShowFailure,
    Action<string> ShowStatus);

/// <summary>
/// The save and failure routing for an edit that waits on a dialog or a catalog request.
/// The plan is held by id through <see cref="PlanReference{T}"/>, so a plan deleted during
/// the wait is reported to the status line instead of dropping the edit silently. A pane
/// that moved to another plan is neither repainted nor shown the first plan's failure.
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

    /// <summary>Status text for a program page that lists no requirements.</summary>
    public const string NoRequirementsMessage = "That program page didn\u2019t include a requirements list.";

    /// <summary>
    /// Saves a catalog year to the plan it was chosen for once <paramref name="load"/> returns
    /// the program. Year choices are numbered per plan in <paramref name="session"/>, so an
    /// older one that finishes late, in any pane, saves nothing. Repainting the plan does not
    /// supersede a choice. A failure reaches the pane only while it still shows that plan.
    /// </summary>
    public static async Task ChooseYearAsync(
        AppSession session,
        PlanReference<DegreePlan> plans,
        Guid planId,
        Func<Task<(CatalogProgram? Program, ProgramRequirements? Requirements)>> load,
        Action<DegreePlan, CatalogProgram> save,
        YearChoiceView view)
    {
        var choice = session.BeginYearChoice(planId);
        CatalogProgram? program;
        ProgramRequirements? requirements;
        try
        {
            (program, requirements) = await load();
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
            return;
        }
        if (!plans.Exists(planId))
        {
            view.ShowStatus(PlanReference<DegreePlan>.DeletedMessage);
            return;
        }
        if (!session.IsCurrentYearChoice(planId, choice)) return;
        if (program is null || requirements is null)
        {
            Fail(NoRequirementsMessage);
            return;
        }
        if (!session.TryUpdateDegreePlan(planId, stored => save(stored, program))) return;
        if (!view.IsLoaded()) view.RepaintWindow();
        else if (plans.Current?.Id == planId) view.Repaint(requirements);

        void Fail(string message)
        {
            if (!plans.Exists(planId))
            {
                view.ShowStatus(PlanReference<DegreePlan>.DeletedMessage);
                return;
            }
            if (!session.IsCurrentYearChoice(planId, choice) || plans.Current?.Id != planId) return;
            if (view.IsLoaded() && view.IsCurrentView()) view.ShowFailure(message);
            else view.ShowStatus("Couldn\u2019t load the requirements. " + message);
        }
    }
}
