// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

namespace TermOrganize.Core.Tests;

public class PrintJobTests
{
    private sealed class FakePrinter(string? stopAt = null, PrintResult stop = PrintResult.Failed) : IPrintSurface
    {
        public List<string> Calls { get; } = [];

        private PrintResult Call(string name)
        {
            Calls.Add(name);
            return name == stopAt ? stop : PrintResult.Printed;
        }

        public PrintResult StartDocument(string name) => Call("start");
        public PrintResult StartPage() => Call("page");
        public PrintResult DrawLine(int row, string text) => Call($"{row}:{text}");
        public PrintResult EndPage() => Call("end page");
        public PrintResult EndDocument() => Call("end");
        public void Abort() => Calls.Add("abort");
    }

    [Fact]
    public void PagesHoldTheirRowsAndWrapLongLines()
    {
        var printer = new FakePrinter();
        Assert.Equal(PrintOutcome.Printed, PrintJob.Run(printer, "Plan", ["abcde", "", "z"], 3, 2));
        Assert.Equal(["start", "page", "0:abc", "1:de", "end page", "page", "1:z", "end page", "end"], printer.Calls);
    }

    [Theory]
    [InlineData("page")]
    [InlineData("0:a")]
    [InlineData("end page")]
    [InlineData("end")]
    public void AFailedStepAbortsTheJobAndIsNotSuccess(string step)
    {
        var printer = new FakePrinter(step);
        var outcome = PrintJob.Run(printer, "Plan", ["a"], 80, 50);
        Assert.Equal(PrintResult.Failed, outcome.Result);
        Assert.StartsWith("Couldn't print the schedule.", outcome.Status("schedule"));
        Assert.Equal([step, "abort"], printer.Calls[^2..]);
    }

    [Fact]
    public void AJobThatNeverStartedIsNotAborted()
    {
        var failed = new FakePrinter("start");
        Assert.Equal(PrintResult.Failed, PrintJob.Run(failed, "Plan", ["a"], 80, 50).Result);
        Assert.Equal(["start"], failed.Calls);
        var canceled = new FakePrinter("start", PrintResult.Canceled);
        Assert.Equal(PrintOutcome.Canceled, PrintJob.Run(canceled, "Plan", ["a"], 80, 50));
        Assert.Equal(PrintResult.Failed, PrintJob.Run(new FakePrinter(), "Plan", [], 80, 50).Result);
    }

    [Fact]
    public void DialogCancellationIsSeparateFromDialogErrors()
    {
        Assert.Null(PrintOutcome.FromDialog(accepted: true, hasPrinter: true, 0));
        Assert.Equal(PrintOutcome.Canceled, PrintOutcome.FromDialog(false, false, 0));
        Assert.Equal("Print was canceled.", PrintOutcome.Canceled.Status("schedule"));
        Assert.Equal(PrintResult.Failed, PrintOutcome.FromDialog(true, false, 0)!.Result);
        Assert.Contains("No printer", PrintOutcome.FromDialog(false, false, 0x1008)!.Error);
        Assert.Contains("0x1005", PrintOutcome.FromDialog(false, false, 0x1005)!.Error);
    }
}
