// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using System.Xml.Linq;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public class ShellShortcutTests
{
    [Theory]
    [InlineData("search", 0x31, "Ctrl+1")]
    [InlineData("subjects", 0x32, "Ctrl+2")]
    [InlineData("saved", 0x33, "Ctrl+3")]
    [InlineData("professors", 0x34, "Ctrl+4")]
    [InlineData("rooms", 0x35, "Ctrl+5")]
    [InlineData("schedules", 0x36, "Ctrl+6")]
    [InlineData("degree", 0x37, "Ctrl+7")]
    [InlineData("watch", 0x38, "Ctrl+8")]
    [InlineData("settings", 0xBC, "Ctrl+,")]
    [InlineData("new-schedule", 0x4E, "Ctrl+N")]
    [InlineData("new-degree", 0x4E, "Ctrl+Shift+N")]
    [InlineData("import", 0x4F, "Ctrl+O")]
    [InlineData("export", 0x45, "Ctrl+E")]
    [InlineData("print", 0x50, "Ctrl+P")]
    [InlineData("reload", 0x52, "Ctrl+R")]
    [InlineData("sidebar", 0x30, "Ctrl+Alt+0")]
    public void EachCommandHasItsDocumentedKey(string id, int key, string text)
    {
        var shortcut = ShellShortcuts.For(id);
        Assert.NotNull(shortcut);
        Assert.Equal(key, shortcut.VirtualKey);
        Assert.Equal(text, shortcut.Text);
    }

    [Fact]
    public void NoTwoCommandsShareAKeyOrAnId()
    {
        Assert.Equal(16, ShellShortcuts.All.Count);
        Assert.Equal(16, ShellShortcuts.All.Select(item => item.Text).Distinct().Count());
        Assert.Equal(16, ShellShortcuts.All.Select(item => item.Id).Distinct().Count());
        Assert.Null(ShellShortcuts.For("unknown"));
        Assert.Null(ShellShortcuts.For(null));
    }

    [Fact]
    public void EveryMenuItemIsTaggedWithItsShortcut()
    {
        var tags = Window().Descendants().Where(item => item.Name.LocalName == "MenuFlyoutItem")
            .Select(item => (string?)item.Attribute("Tag") ?? "").ToList();
        Assert.Equal(ShellShortcuts.All.Select(item => item.Id).Order(), tags.Order());
    }

    [Fact]
    public void NumberKeysFollowTheSidebarOrder()
    {
        var sidebar = Window().Descendants().Where(item => item.Name.LocalName == "NavigationViewItem")
            .Select(item => (string?)item.Attribute("Tag")).ToList();
        var numbered = ShellShortcuts.All.Where(item => item.IsPage && char.IsDigit(item.KeyLabel[0]))
            .OrderBy(item => item.VirtualKey).Select(item => (string?)item.Id);
        Assert.Equal(sidebar, numbered);
    }

    private static XDocument Window([CallerFilePath] string here = "") => XDocument.Load(
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "TermOrganize.App", "MainWindow.xaml"));
}
