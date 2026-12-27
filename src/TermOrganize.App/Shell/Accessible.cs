// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using TermOrganize.Core;

namespace TermOrganize;

internal static class Accessible
{
    /// <summary>Sets the name Narrator reads. For controls with no header, or with text that is not enough alone.</summary>
    public static T Named<T>(this T element, string name) where T : DependencyObject
    {
        AutomationProperties.SetName(element, name);
        return element;
    }

    /// <summary>Names one of several identical buttons after the item it acts on.</summary>
    public static T NamedFor<T>(this T element, string label, string? subject) where T : DependencyObject =>
        element.Named(AccessibleText.Action(label, subject));
}
