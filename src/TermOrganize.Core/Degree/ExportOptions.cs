// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// Decides whether a PDF export or print includes the student name and ID. The default is
/// always no: only an explicit opt-in on a plan that actually has student info turns it on.
/// </summary>
public static class DegreeExportOptions
{
    /// <summary>True when the UI should ask the user about including student name and ID.</summary>
    public static bool NeedsStudentChoice(DegreePlan plan) => plan.HasStudentInfo();

    /// <summary>Opt-in only: null (no answer), false, or a plan without student info all mean no.</summary>
    public static bool IncludeStudent(DegreePlan plan, bool? optedIn) => optedIn == true && plan.HasStudentInfo();

    public static byte[] RenderPdf(DegreePlan plan, bool? optedIn = null, DateTimeOffset? printedAt = null) =>
        DegreePlanPdf.Render(plan, printedAt, IncludeStudent(plan, optedIn));

    public static List<string> PrintHeader(DegreePlan plan, DateTimeOffset printedAt, bool? optedIn = null) =>
        DegreePlanFormat.HeaderLines(plan, printedAt, IncludeStudent(plan, optedIn));
}
