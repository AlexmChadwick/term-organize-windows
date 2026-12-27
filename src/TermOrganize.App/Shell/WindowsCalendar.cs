// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;
using Windows.ApplicationModel.Appointments;

namespace TermOrganize;

/// <summary>
/// Writes a schedule into an app calendar named Term Organize, one appointment per class date.
/// Weekly recurrence is not used: its zone is up to the provider, and a class must stay at its
/// Eastern time across a clock change.
/// </summary>
internal sealed class WindowsCalendar : IScheduleCalendarStore
{
    /// <summary>Shared by every schedules page, so leaving the page cannot start a second batch.</summary>
    public static ScheduleCalendarSaver Saver { get; } = new();

    private readonly AppointmentCalendar _calendar;

    private WindowsCalendar(AppointmentCalendar calendar) => _calendar = calendar;

    public static Task<ScheduleCalendarSave> AddAsync(IReadOnlyList<ScheduleExportEvent> events) =>
        Saver.AddAsync(events, OpenAsync);

    private static async Task<IScheduleCalendarStore> OpenAsync()
    {
        var store = await AppointmentManager.RequestStoreAsync(AppointmentStoreAccessType.AppCalendarsReadWrite)
            ?? throw new UnauthorizedAccessException();
        AppointmentCalendar? calendar = null;
        foreach (var existing in await store.FindAppointmentCalendarsAsync())
        {
            if (existing.DisplayName == "Term Organize") calendar = existing;
        }
        calendar ??= await store.CreateAppointmentCalendarAsync("Term Organize");
        return new WindowsCalendar(calendar);
    }

    public async Task SaveAsync(ScheduleExportEvent appointment) =>
        await _calendar.SaveAppointmentAsync(new Appointment
        {
            Subject = appointment.Title,
            Location = appointment.Location ?? "",
            Details = appointment.Notes,
            StartTime = appointment.StartTime,
            AllDay = appointment.IsAllDay,
            Duration = appointment.Duration,
        });
}
