// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core;

public enum PrintResult
{
    Printed,
    Canceled,
    Failed,
}

/// <summary>How a print request ended. <see cref="Error"/> is set only for a failure.</summary>
public sealed record PrintOutcome(PrintResult Result, string? Error = null)
{
    public static PrintOutcome Printed { get; } = new(PrintResult.Printed);
    public static PrintOutcome Canceled { get; } = new(PrintResult.Canceled);
    public static PrintOutcome Failed(string error) => new(PrintResult.Failed, error);

    /// <summary>
    /// Reads the print dialog's answer. Null means a printer was chosen and the job can start.
    /// A refused dialog with no extended error is the person pressing Cancel.
    /// </summary>
    public static PrintOutcome? FromDialog(bool accepted, bool hasPrinter, uint extendedError)
    {
        const uint noDefaultPrinter = 0x1008;
        if (accepted) return hasPrinter ? null : Failed("The printer could not be opened.");
        return extendedError switch
        {
            0 => Canceled,
            noDefaultPrinter => Failed("No printer is installed."),
            _ => Failed($"The print dialog could not open (error 0x{extendedError:X4})."),
        };
    }

    public string Status(string what) => Result switch
    {
        PrintResult.Printed => $"Sent the {what} to the printer.",
        PrintResult.Canceled => "Print was canceled.",
        _ => $"Couldn't print the {what}. {Error}",
    };
}

/// <summary>The page calls a printer needs. Each reports whether it worked.</summary>
public interface IPrintSurface
{
    PrintResult StartDocument(string name);
    PrintResult StartPage();
    PrintResult DrawLine(int row, string text);
    PrintResult EndPage();
    PrintResult EndDocument();
    void Abort();
}

/// <summary>Lays text out on pages and stops, aborting the job, at the first call that fails.</summary>
public static class PrintJob
{
    public static PrintOutcome Run(
        IPrintSurface surface, string name, IReadOnlyList<string> lines, int charactersPerLine, int linesPerPage)
    {
        if (lines.Count == 0) return PrintOutcome.Failed("There is nothing to print.");
        var opened = surface.StartDocument(name);
        if (opened != PrintResult.Printed) return Stopped(opened, "The print job could not start.");
        var finished = false;
        try
        {
            foreach (var page in Wrap(lines, Math.Max(1, charactersPerLine)).Chunk(Math.Max(1, linesPerPage)))
            {
                var step = surface.StartPage();
                if (step != PrintResult.Printed) return Stopped(step, "A page could not start.");
                for (var row = 0; row < page.Length; row++)
                {
                    if (page[row].Length == 0) continue;
                    step = surface.DrawLine(row, page[row]);
                    if (step != PrintResult.Printed) return Stopped(step, "Text could not be drawn on the page.");
                }
                step = surface.EndPage();
                if (step != PrintResult.Printed) return Stopped(step, "A page could not be sent to the printer.");
            }
            var closed = surface.EndDocument();
            if (closed != PrintResult.Printed) return Stopped(closed, "The print job could not finish.");
            finished = true;
            return PrintOutcome.Printed;
        }
        finally
        {
            if (!finished) surface.Abort();
        }
    }

    private static PrintOutcome Stopped(PrintResult step, string error) =>
        step == PrintResult.Canceled ? PrintOutcome.Canceled : PrintOutcome.Failed(error);

    private static IEnumerable<string> Wrap(IReadOnlyList<string> lines, int width)
    {
        foreach (var line in lines)
        {
            if (line.Length <= width)
            {
                yield return line;
                continue;
            }
            for (var i = 0; i < line.Length; i += width)
                yield return line.Substring(i, Math.Min(width, line.Length - i));
        }
    }
}
