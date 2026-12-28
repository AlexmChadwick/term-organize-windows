// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

/// <summary>Degree audit PDF import: malformed files, unreadable paths, and routing.</summary>
public class DegreePlanPdfTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    public static IEnumerable<object[]> MalformedPdfs()
    {
        yield return new object[] { Array.Empty<byte>() };
        yield return new object[] { Utf8("%PDF") };
        yield return new object[] { Utf8("%PDF-") };
        yield return new object[] { Utf8("%PDF-1.4\n") };
        yield return new object[] { Utf8("%PDF-1.7\n" + new string('x', 500)) };
        yield return new object[] { Utf8("%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF") };
    }

    [Theory]
    [MemberData(nameof(MalformedPdfs))]
    public void MalformedPdfIsUnreadableNotACrash(byte[] bytes)
    {
        Assert.Null(DegreePlanImporter.TextFromPdf(bytes));
        var error = Assert.Throws<DegreePlanFormat.ImportException>(() => DegreePlanImporter.Import(bytes, "broken.pdf", pdf: true));
        Assert.Equal(DegreePlanFormat.ImportErrorKind.Unreadable, error.Kind);
    }

    [Fact]
    public void TruncatedExportIsUnreadableNotACrash()
    {
        var plan = DegreePlanFormat.Parse(DegreePlanTests.SampleExport).Plan;
        var pdf = DegreePlanPdf.Render(plan, plan.PrintedAt);
        var truncated = pdf[..(pdf.Length / 2)];

        Assert.Null(DegreePlanImporter.TextFromPdf(truncated));
        var error = Assert.Throws<DegreePlanFormat.ImportException>(() => DegreePlanImporter.Import(truncated, "view-plan.pdf", pdf: true));
        Assert.Equal(DegreePlanFormat.ImportErrorKind.Unreadable, error.Kind);
    }

    [Fact]
    public void CorruptXrefIsUnreadableNotACrash()
    {
        var plan = DegreePlanFormat.Parse(DegreePlanTests.SampleExport).Plan;
        var pdf = DegreePlanPdf.Render(plan, plan.PrintedAt);
        var corrupted = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(pdf).Replace("xref", "xReF", StringComparison.Ordinal));

        Assert.Null(DegreePlanImporter.TextFromPdf(corrupted));
        var error = Assert.Throws<DegreePlanFormat.ImportException>(() => DegreePlanImporter.Import(corrupted, "view-plan.pdf", pdf: true));
        Assert.Equal(DegreePlanFormat.ImportErrorKind.Unreadable, error.Kind);
    }

    [Fact]
    public void MissingFileIsUnreadable()
    {
        var path = Path.Combine(Path.GetTempPath(), "term-organize-missing-" + Guid.NewGuid().ToString("N") + ".pdf");
        var error = Assert.Throws<DegreePlanFormat.ImportException>(() => DegreePlanImporter.Import(path));
        Assert.Equal(DegreePlanFormat.ImportErrorKind.Unreadable, error.Kind);
    }

    [Fact]
    public void HeaderWithoutTheDashIsNotTreatedAsPdf()
    {
        // Swift checks the full "%PDF-" magic, so "%PDFX" stays a text file and fails as a plan.
        var error = Assert.Throws<DegreePlanFormat.ImportException>(() =>
            DegreePlanImporter.Import(Utf8("%PDFX notes\njust text\n"), "notes.txt"));
        Assert.Equal(DegreePlanFormat.ImportErrorKind.NotADegreePlan, error.Kind);
    }

    [Fact]
    public void PlainTextPlanStillImportsFromAPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "term-organize-plan-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            File.WriteAllText(path, DegreePlanTests.SampleExport);
            var result = DegreePlanImporter.Import(path);
            Assert.Equal("New Plan", result.Plan.Name);
            Assert.Equal(6, result.Plan.Completed.Count);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void TextNamedPdfIsUnreadable()
    {
        var path = Path.Combine(Path.GetTempPath(), "term-organize-plan-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            File.WriteAllText(path, DegreePlanTests.SampleExport);
            var error = Assert.Throws<DegreePlanFormat.ImportException>(() => DegreePlanImporter.Import(path));
            Assert.Equal(DegreePlanFormat.ImportErrorKind.Unreadable, error.Kind);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
