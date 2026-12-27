// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;
using Windows.ApplicationModel.Appointments;

namespace TermOrganize;

/// <summary>
/// Writes a schedule into an app calendar named Term Organize.
/// If the Appointments API refuses, the caller still has the .ics export.
/// </summary>
internal static class WindowsCalendar
{
    public sealed class Result
    {
        public int Added { get; init; }
        public required string Message { get; init; }
        public bool UsedIcsFallback { get; init; }
    }

    public static async Task<Result> AddAsync(IReadOnlyList<ScheduleExportEvent> events)
    {
        if (events.Count == 0)
            return new Result { Message = ScheduleExportException.NothingToExport.Message };
        try
        {
            var store = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AppCalendarsReadWrite);
            AppointmentCalendar? calendar = null;
            foreach (var existing in await store.FindAppointmentCalendarsAsync())
            {
                if (existing.DisplayName == "Term Organize") calendar = existing;
            }
            calendar ??= await store.CreateAppointmentCalendarAsync("Term Organize");
            foreach (var draft in events)
            {
                var appointment = new Appointment
                {
                    Subject = draft.Title,
                    Location = draft.Location ?? "",
                    Details = draft.Notes,
                    StartTime = draft.StartTime,
                    AllDay = draft.IsAllDay,
                    Duration = draft.Duration,
                };
                if (draft.Until is DateTimeOffset until)
                {
                    appointment.Recurrence = new AppointmentRecurrence
                    {
                        Unit = AppointmentRecurrenceUnit.Weekly,
                        Interval = 1,
                        DaysOfWeek = Days(DaySet.FromIndices(draft.Weekdays)),
                        Until = until,
                    };
                }
                await calendar.SaveAppointmentAsync(appointment);
            }
            var noun = events.Count == 1 ? "event" : "events";
            return new Result { Added = events.Count, Message = $"Added {events.Count} {noun} to the Term Organize calendar." };
        }
        catch (Exception ex)
        {
            return new Result
            {
                UsedIcsFallback = true,
                Message = "Windows Calendar didn\u2019t take the events (" + ex.Message + "). Export .ics and open that file in Calendar.",
            };
        }
    }

    private static AppointmentDaysOfWeek Days(DaySet days)
    {
        AppointmentDaysOfWeek mask = 0;
        if (days.Contains(0)) mask |= AppointmentDaysOfWeek.Sunday;
        if (days.Contains(1)) mask |= AppointmentDaysOfWeek.Monday;
        if (days.Contains(2)) mask |= AppointmentDaysOfWeek.Tuesday;
        if (days.Contains(3)) mask |= AppointmentDaysOfWeek.Wednesday;
        if (days.Contains(4)) mask |= AppointmentDaysOfWeek.Thursday;
        if (days.Contains(5)) mask |= AppointmentDaysOfWeek.Friday;
        if (days.Contains(6)) mask |= AppointmentDaysOfWeek.Saturday;
        return mask;
    }
}
