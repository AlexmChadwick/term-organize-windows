// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using TermOrganize.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace TermOrganize;

/// <summary>
/// <c>--screenshot-sweep &lt;directory&gt;</c> walks every sidebar page, then course detail,
/// generated schedules, the survey, a populated watchlist, About, and the welcome dialog,
/// in light and dark at 1440×900 and 800×900. Popups are not in the visual tree, so those
/// states are drawn as overlays and captured with <see cref="RenderTargetBitmap"/>.
/// </summary>
internal static class ScreenshotSweep
{
    public static bool Enabled { get; private set; }
    public static string Directory { get; private set; } = "ui-sweep";

    private static readonly object Gate = new();
    private static int _hooks;

    private static readonly (string Name, int Width, int Height)[] Sizes =
    [
        ("1440x900", 1440, 900),
        ("800x900", 800, 900),
    ];

    private static readonly (string Name, ElementTheme Theme)[] Themes =
    [
        ("light", ElementTheme.Light),
        ("dark", ElementTheme.Dark),
    ];

    private static readonly string[] Pages =
    [
        "search", "subjects", "saved", "professors", "rooms", "schedules", "degree", "watch", "settings",
    ];

    private static readonly string[] States =
    [
        "course", "generated", "survey", "watch-items", "about", "dialog",
    ];

    public static void Configure(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].Equals("--screenshot-sweep", StringComparison.OrdinalIgnoreCase)) continue;
            Enabled = true;
            if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
            {
                var dir = args[i + 1].Trim().Trim('"');
                Directory = Path.GetFullPath(dir);
            }
        }
    }

    /// <summary>
    /// Records crashes that happen before <see cref="Main"/>, including the Windows App SDK module initializer.
    /// </summary>
    public static void EnsureHooks()
    {
        if (Interlocked.Exchange(ref _hooks, 1) != 0) return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) WriteError(ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            if (!Enabled) return;
            WriteError(e.Exception);
            e.SetObserved();
        };
        try
        {
            Configure(Environment.GetCommandLineArgs());
        }
        catch (Exception ex)
        {
            WriteError(ex);
        }
    }

    public static void Log(string message)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(
                    Path.Combine(Directory, "sweep.log"),
                    $"{DateTime.UtcNow:O} {message}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // The workflow still has the process exit code and the event log.
        }
    }

    public static void WriteError(Exception? ex)
    {
        if (!Enabled) return;
        var text = Describe(ex);
        Log(text);
        try
        {
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(Path.Combine(Directory, "error.txt"), text + Environment.NewLine + Environment.NewLine);
            }
        }
        catch (Exception)
        {
            // The workflow still has the process exit code and the event log.
        }
    }

    public static string Describe(Exception? ex)
    {
        if (ex is null) return "Unknown exception";
        var builder = new StringBuilder();
        var seen = new HashSet<Exception>();
        Walk(ex, 0);
        return builder.ToString();

        void Walk(Exception current, int depth)
        {
            if (depth > 8 || !seen.Add(current)) return;
            if (builder.Length > 0) builder.AppendLine("---- inner ----");
            builder.AppendLine(current.GetType().FullName);
            builder.Append("Message: ").AppendLine(current.Message);
            builder.Append("HResult: 0x").AppendLine(current.HResult.ToString("X8"));
            AppendXamlPosition(builder, current);
            try
            {
                foreach (var prop in current.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
                {
                    if (prop.GetIndexParameters().Length > 0) continue;
                    if (prop.Name is "Message" or "InnerException" or "StackTrace" or "Data" or "TargetSite" or "HelpLink" or "Source" or "HResult")
                        continue;
                    object? value;
                    try { value = prop.GetValue(current); }
                    catch (Exception) { continue; }
                    if (value is null or "") continue;
                    builder.Append(prop.Name).Append(": ").AppendLine(value.ToString());
                }
            }
            catch (Exception)
            {
                // Some COM exception projections throw when reflecting.
            }
            if (current.Data.Count > 0)
            {
                foreach (var key in current.Data.Keys)
                    builder.Append("Data[").Append(key).Append("]: ").AppendLine(current.Data[key]?.ToString());
            }
            if (!string.IsNullOrWhiteSpace(current.StackTrace)) builder.AppendLine(current.StackTrace);
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions) Walk(inner, depth + 1);
            }
            else if (current.InnerException is not null)
            {
                Walk(current.InnerException, depth + 1);
            }
        }
    }

    private static void AppendXamlPosition(StringBuilder builder, Exception ex)
    {
        var message = ex.Message ?? "";
        var match = Regex.Match(message, @"Line:?\s*(\d+).{0,40}?Position:?\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (match.Success)
            builder.Append("XAML line ").Append(match.Groups[1].Value).Append(", position ").Append(match.Groups[2].Value).AppendLine();
        foreach (var name in new[] { "LineNumber", "LinePosition", "Line", "Position", "BaseUri" })
        {
            var prop = ex.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (prop?.GetIndexParameters().Length > 0) continue;
            object? value = null;
            try { value = prop?.GetValue(ex); }
            catch (Exception) { continue; }
            if (value is null) continue;
            builder.Append("XAML ").Append(name).Append(": ").AppendLine(value.ToString());
        }
    }

    public static async Task CaptureAsync(MainWindow window)
    {
        System.IO.Directory.CreateDirectory(Directory);
        Log($"capture directory {Directory}");
        var root = (FrameworkElement)window.Content;
        var laidOut = DateTime.UtcNow.AddSeconds(20);
        while (root.ActualWidth < 200 && DateTime.UtcNow < laidOut)
            await Task.Delay(100);
        if (root.ActualWidth < 200)
            throw new InvalidOperationException($"The window did not lay out (width {root.ActualWidth:0}).");
        Log($"laid out {root.ActualWidth:0}x{root.ActualHeight:0}");

        var catalog = DateTime.UtcNow.AddSeconds(30);
        while (App.Session.Index is null && App.Session.Error is null && DateTime.UtcNow < catalog)
            await Task.Delay(100);
        Log(App.Session.Error is null ? "catalog ready" : "catalog error: " + App.Session.Error);

        foreach (var size in Sizes)
        {
            window.ResizeForCapture(size.Width, size.Height);
            await Task.Delay(200);
            foreach (var theme in Themes)
            {
                window.ApplyCaptureTheme(theme.Theme);
                await Task.Delay(150);
                foreach (var page in Pages)
                    await Shot(window, root, theme.Name, size.Name, page);
            }
        }
        foreach (var size in Sizes)
        {
            window.ResizeForCapture(size.Width, size.Height);
            await Task.Delay(200);
            foreach (var theme in Themes)
            {
                window.ApplyCaptureTheme(theme.Theme);
                await Task.Delay(150);
                foreach (var state in States)
                    await Shot(window, root, theme.Name, size.Name, state);
            }
        }
        window.HideCaptureOverlay();
        await CheckCourseWindowsAsync(window, App.Session);
        await CheckWatchStatusAsync(window, App.Session);
        Log("capture finished");
    }

    private static async Task CheckCourseWindowsAsync(MainWindow window, AppSession session)
    {
        var selected = session.Index ?? throw new InvalidOperationException("No catalog for the window check.");
        var code = BundledCatalog.TermCodes().First(code => code != selected.Term.Code);
        var source = await Task.Run(() => CatalogIndex.Build(BundledCatalog.Load(code)));
        var instructor = source.Instructors.First(item => item.Crns.Count == 1);
        var key = instructor.CourseKeys.Single();
        var expected = $"{key} \u00b7 {source.Term.Name}";
        var failures = new List<string>();

        // This term has not been selected yet. Opening a watch must load it without switching terms.
        var watch = new WatchPage(session, window);
        await watch.OpenCourseAsync(new WatchItem { TermCode = code, Crn = instructor.Crns.Single(), CourseKey = key });
        if (CourseWindow.Latest?.Title != expected || session.Term?.Code != selected.Term.Code)
            failures.Add("Watchlist did not open the watched term independently.");
        CourseWindow.Latest?.Close();

        session.Catalogs.Remember(source);
        var entry = ProfessorDirectoryEntry.FromSummary(instructor);
        var professor = ProfessorWindow.Open(session, entry);
        session.Catalogs.Remember(selected);
        var table = ((Grid)professor.Content).Children.OfType<SortableTable>().Single();
        table.OpenRow(0);
        if (CourseWindow.Latest?.Title != expected)
            failures.Add("The professor's section opened in the wrong term.");
        if (professor.Title != $"{entry.DisplayName} \u00b7 {source.Term.Name}")
            failures.Add("The professor window lost its original term.");
        CourseWindow.Latest?.Close();
        professor.Close();

        if (failures.Count > 0) throw new InvalidOperationException(string.Join(" ", failures));
        Log("watchlist and professor course windows kept their terms");
    }

    private static async Task CheckWatchStatusAsync(MainWindow window, AppSession session)
    {
        var selected = session.Index ?? throw new InvalidOperationException("No catalog for the status check.");
        var other = session.Catalogs.NewestFirst().First(index => index.Term.Code != selected.Term.Code);
        const string warning = "Reload warning that a watch load must keep.";
        var failures = new List<string>();

        // Hold both terms' loads open so two pages, as after navigating away and back, overlap.
        var slow = new TaskCompletionSource();
        var fast = new TaskCompletionSource();
        var slowLoad = window.WatchLoads.Run(other.Term.Code, () => slow.Task);
        var fastLoad = window.WatchLoads.Run(selected.Term.Code, () => fast.Task);

        window.SetStatus(warning);
        var first = new WatchPage(session, window).OpenCourseAsync(Watch(other));
        var second = new WatchPage(session, window).OpenCourseAsync(Watch(selected));
        fast.SetResult();
        await fastLoad;
        await second;
        if (first.IsCompleted) failures.Add("A new watchlist page did not join the running load.");
        if (window.StatusText != WatchPage.LoadingMessage)
            failures.Add("A fast load cleared the line while another page was loading.");
        CourseWindow.Latest?.Close();

        slow.SetResult();
        await slowLoad;
        await first;
        if (window.StatusText != warning) failures.Add("The warning on the status line was not restored.");
        CourseWindow.Latest?.Close();
        window.SetStatus("");

        if (failures.Count > 0) throw new InvalidOperationException(string.Join(" ", failures));
        Log("watchlist pages shared the status line");

        static WatchItem Watch(CatalogIndex index)
        {
            var section = index.SectionsByCrn.Values.First(item => item.Crn.Length > 0);
            return new WatchItem { TermCode = index.Term.Code, Crn = section.Crn, CourseKey = section.CourseKey };
        }
    }

    private static async Task Shot(MainWindow window, FrameworkElement root, string theme, string size, string page)
    {
        Log($"page {theme} {size} {page}");
        window.PrepareCapture(page);
        root.UpdateLayout();
        await Task.Delay(120);
        var path = Path.Combine(Directory, $"{theme}-{size}-{page}.png");
        await SaveAsync(root, path);
    }

    private static async Task SaveAsync(UIElement element, string path)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var bitmap = new RenderTargetBitmap();
                await bitmap.RenderAsync(element);
                if (bitmap.PixelWidth == 0 || bitmap.PixelHeight == 0)
                    throw new InvalidOperationException($"Render of {path} was empty.");
                var pixels = (await bitmap.GetPixelsAsync()).ToArray();
                using var stream = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    (uint)bitmap.PixelWidth,
                    (uint)bitmap.PixelHeight,
                    96,
                    96,
                    pixels);
                await encoder.FlushAsync();
                stream.Seek(0);
                await using var file = File.Create(path);
                await stream.AsStreamForRead().CopyToAsync(file);
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                await Task.Delay(200);
            }
        }
        throw new InvalidOperationException($"Could not write {path}.", last);
    }
}
