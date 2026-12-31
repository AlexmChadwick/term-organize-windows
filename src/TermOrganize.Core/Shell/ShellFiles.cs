// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

public enum DesktopExport { Data, Schedule, CalendarFallback, ScheduleImage, DegreePdf }

/// <summary>Keep paths, plan names and exception details out of the live status line.</summary>
public static class ShellFiles
{
    public static ShellStatus ExportToDesktop(DesktopExport kind, string fileName, Action<string> write, string? desktop = null)
    {
        try
        {
            desktop ??= Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop))
                return new("Couldn\u2019t find the Desktop. Check that the folder is available and try again.");
            write(Path.Combine(desktop, fileName));
        }
        catch (Exception error)
        {
            return new(error switch
            {
                UnauthorizedAccessException => "Couldn\u2019t export to the Desktop. Check your write permissions and try again.",
                IOException => "Couldn\u2019t export to the Desktop. Close any open copy and check available disk space.",
                _ => "Couldn\u2019t export to the Desktop. Try again.",
            });
        }

        return new(kind switch
        {
            DesktopExport.Data => "Exported your data to the Desktop.",
            DesktopExport.Schedule => "Exported the schedule to the Desktop.",
            DesktopExport.CalendarFallback => "Windows Calendar couldn\u2019t add all events. Open the calendar file on the Desktop.",
            DesktopExport.ScheduleImage => "Exported the schedule image to the Desktop.",
            DesktopExport.DegreePdf => "Exported the degree plan PDF to the Desktop.",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        });
    }

    public static ShellStatus ImportFailed(Exception error) => new(error switch
    {
        DegreePlanFormat.ImportException plan => DegreePlanFormat.ImportException.MessageFor(plan.Kind),
        System.Text.Json.JsonException => "Couldn\u2019t import your data. Choose a JSON file exported by Term Organize.",
        UnauthorizedAccessException => "Couldn\u2019t import the file. Check your file permissions and try again.",
        IOException => "Couldn\u2019t read the file. Check that it is available and try again.",
        _ => "Couldn\u2019t import the file. Check the file format and try again.",
    });
}
