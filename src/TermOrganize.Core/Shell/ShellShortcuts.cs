// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

/// <summary>
/// One main-window shortcut. Every shortcut uses Ctrl. <paramref name="Id"/> matches the menu item's Tag,
/// and for a sidebar page it is also the page's tag.
/// </summary>
public sealed record ShellShortcut(string Id, int VirtualKey, string KeyLabel, bool IsPage = false, bool Shift = false, bool Alt = false)
{
    /// <summary>The key combination as the menu shows it, such as Ctrl+Shift+N.</summary>
    public string Text => "Ctrl+" + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + KeyLabel;
}

/// <summary>The window's key bindings and the menu text both come from this list, so they cannot disagree.</summary>
public static class ShellShortcuts
{
    public const string NewSchedule = "new-schedule";
    public const string NewDegreePlan = "new-degree";
    public const string Import = "import";
    public const string Export = "export";
    public const string Print = "print";
    public const string Reload = "reload";
    public const string Sidebar = "sidebar";

    /// <summary>VK_OEM_COMMA. Windows.System.VirtualKey has no named member for it.</summary>
    private const int Comma = 188;

    public static IReadOnlyList<ShellShortcut> All { get; } =
    [
        Page("search", '1'),
        Page("subjects", '2'),
        Page("saved", '3'),
        Page("professors", '4'),
        Page("rooms", '5'),
        Page("schedules", '6'),
        Page("degree", '7'),
        Page("watch", '8'),
        new("settings", Comma, ",", IsPage: true),
        Letter(NewSchedule, 'N'),
        Letter(NewDegreePlan, 'N', shift: true),
        Letter(Import, 'O'),
        Letter(Export, 'E'),
        Letter(Print, 'P'),
        Letter(Reload, 'R'),
        new(Sidebar, '0', "0", Alt: true),
    ];

    public static ShellShortcut? For(string? id) => All.FirstOrDefault(item => item.Id == id);

    // Virtual key codes for 0 to 9 and A to Z equal their ASCII codes.
    private static ShellShortcut Page(string id, char digit) => new(id, digit, digit.ToString(), IsPage: true);
    private static ShellShortcut Letter(string id, char letter, bool shift = false) => new(id, letter, letter.ToString(), Shift: shift);
}
