// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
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
    public void CorruptXrefStillRecoversThePlan()
    {
        // PdfPig rebuilds a broken xref by scanning the objects, like PDFKit reading past a bad
        // table, so the import keeps working instead of failing or crashing.
        var plan = DegreePlanFormat.Parse(DegreePlanTests.SampleExport).Plan;
        var pdf = DegreePlanPdf.Render(plan, plan.PrintedAt);
        var corrupted = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(pdf).Replace("xref", "xReF", StringComparison.Ordinal));

        var text = DegreePlanImporter.TextFromPdf(corrupted);
        Assert.NotNull(text);
        Assert.Contains("New Plan", text);
        var imported = DegreePlanImporter.Import(corrupted, "view-plan.pdf", pdf: true).Plan;
        Assert.Equal("New Plan", imported.Name);
        Assert.Equal(6, imported.Completed.Count);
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

    [Fact]
    public void JitteredBaselinesStayOnOneLine()
    {
        // Two halves of one course line drawn half a point apart vertically. Grouping by an
        // exact rounded baseline splits them into two lines and loses the course; grouping by
        // proximity keeps the printed line whole.
        var content = "BT\n/F1 12 Tf\n1 0 0 1 126 788 Tm\n(CS 1800 (4.0 Hours) Discrete) Tj\n" +
            "1 0 0 1 400 788.5 Tm\n(Structures) Tj\nET\n";
        var text = DegreePlanImporter.TextFromPdf(PdfWithContent(content));

        Assert.NotNull(text);
        var line = Assert.Single(ExtractedLines(text));
        Assert.Equal("CS 1800 (4.0 Hours) Discrete Structures", line);
    }

    [Fact]
    public void ExtractedLinesRunTopToBottom()
    {
        var content = "BT\n/F1 12 Tf\n1 0 0 1 126 700 Tm\n(Lower line) Tj\n" +
            "1 0 0 1 126 718.4 Tm\n(Upper line) Tj\nET\n";
        var text = DegreePlanImporter.TextFromPdf(PdfWithContent(content));

        Assert.NotNull(text);
        Assert.Equal(["Upper line", "Lower line"], ExtractedLines(text));
    }

    [Fact]
    public void WinAnsiCharactersRoundTripThroughThePdf()
    {
        var printed = new DateTimeOffset(2026, 10, 3, 12, 42, 0, TimeSpan.Zero);
        var plan = new DegreePlan
        {
            Name = "Plan \u2013 One",
            Completed = [new DegreePlanCourse(new CourseKey("CS", "1800"), "Caf\u00e9 \u2019X\u2019 \u2022 \u2122", 4)],
        };
        var pdf = DegreePlanPdf.Render(plan, printed);

        var text = DegreePlanImporter.TextFromPdf(pdf);
        Assert.NotNull(text);
        Assert.Contains("Caf\u00e9 \u2019X\u2019 \u2022 \u2122", text);
        Assert.Contains("Plan \u2013 One", text);

        var imported = DegreePlanImporter.Import(pdf, "view-plan.pdf", pdf: true).Plan;
        Assert.Equal("Plan \u2013 One", imported.Name);
        Assert.Equal("Caf\u00e9 \u2019X\u2019 \u2022 \u2122", imported.Completed[0].Title);
    }

    [Fact]
    public void CharactersOutsideWinAnsiDegradeToQuestionMarks()
    {
        var printed = new DateTimeOffset(2026, 10, 3, 12, 42, 0, TimeSpan.Zero);
        var plan = new DegreePlan
        {
            Name = "Plain",
            Completed = [new DegreePlanCourse(new CourseKey("CS", "1800"), "A \u2500 B \uFB01 C", 4)],
        };
        var text = DegreePlanImporter.TextFromPdf(DegreePlanPdf.Render(plan, printed));

        Assert.NotNull(text);
        Assert.Contains("A ? B ? C", text);
    }

    [Fact]
    public void TemporaryFileKeepsTheAuditFileName()
    {
        var plan = new DegreePlan { Name = "Temp " + Guid.NewGuid().ToString("N") };
        var path = DegreePlanPdf.TemporaryFile(plan, includeStudent: false);
        try
        {
            Assert.EndsWith(" \u2013 view-plan.pdf", path);
            Assert.True(File.Exists(path));
            Assert.Equal(plan.Name, DegreePlanImporter.Import(path).Plan.Name);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void FractionalCreditsRoundTripThroughTextAndPdf()
    {
        var printed = new DateTimeOffset(2026, 10, 3, 12, 42, 0, TimeSpan.Zero);
        var plan = new DegreePlan
        {
            Name = "Fractional",
            Completed =
            [
                new DegreePlanCourse(new CourseKey("CS", "1800"), "Half Credit", 0.5),
                new DegreePlanCourse(new CourseKey("CS", "1802"), "One And Half", 1.5),
            ],
            Terms =
            [
                new DegreePlanTerm
                {
                    Season = PlanSeason.Spring,
                    Year = 2027,
                    Courses =
                    [
                        new DegreePlanCourse(new CourseKey("CS", "2500"), "Two And Half", 2.5),
                        new DegreePlanCourse(new CourseKey("CS", "2510"), "One Credit", 1),
                    ],
                },
            ],
        };

        var text = DegreePlanFormat.Text(plan, printed, includeStudent: false);
        Assert.Contains("(0.5 Hours)", text);
        Assert.Contains("(1.5 Hours)", text);
        Assert.Contains("(1.0 Hour)", text);
        Assert.Contains("Spring  2027 (3.5 Hours) ", text);

        var fromText = DegreePlanFormat.Parse(text).Plan;
        Assert.Equal([0.5, 1.5], fromText.Completed.Select(course => course.Credits));
        Assert.Equal([2.5, 1.0], fromText.Terms[0].Courses.Select(course => course.Credits));
        Assert.Equal(3.5, fromText.Terms[0].Credits);

        var fromPdf = DegreePlanImporter.Import(DegreePlanPdf.Render(plan, printed), "view-plan.pdf", pdf: true).Plan;
        Assert.Equal([0.5, 1.5], fromPdf.Completed.Select(course => course.Credits));
        Assert.Equal([2.5, 1.0], fromPdf.Terms[0].Courses.Select(course => course.Credits));
        Assert.Equal(3.5, fromPdf.Terms[0].Credits);
    }

    [Fact]
    public void ImportKeepsFractionalCreditsWithoutClamping()
    {
        // Clamping to a catalog range is the refresh's job (VariableCredits), not the format
        // layer's: an imported row keeps the hours the audit printed, like Swift does.
        var text = "Degree Audit Plan Name: New Plan\nCompleted Courses:\nCS 4990 (1.5 Hours) Special Topics\n";
        var plan = DegreePlanFormat.Parse(text).Plan;
        Assert.Equal(1.5, plan.Completed[0].Credits);
    }

    [Fact]
    public void HoursFormatMatchesTheAudit()
    {
        Assert.Equal("(0.0 Hours)", DegreePlanFormat.Hours(0));
        Assert.Equal("(1.0 Hour)", DegreePlanFormat.Hours(1));
        Assert.Equal("(1.5 Hours)", DegreePlanFormat.Hours(1.5));
        Assert.Equal("(4.0 Hours)", DegreePlanFormat.Hours(4));
        Assert.Equal("(13.0 Hours)", DegreePlanFormat.Hours(13));
    }

    private static string[] ExtractedLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>A one-page PDF whose content stream is supplied verbatim, with a correct xref.</summary>
    private static byte[] PdfWithContent(string content)
    {
        var objects = new[]
        {
            "1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n",
            "2 0 obj << /Type /Pages /Count 1 /Kids [3 0 R] >> endobj\n",
            "3 0 obj << /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >> endobj\n",
            "4 0 obj << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> endobj\n",
            $"5 0 obj << /Length {Encoding.ASCII.GetByteCount(content)} >> stream\n{content}endstream\nendobj\n",
        };
        var builder = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int> { 0 };
        foreach (var obj in objects)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(builder.ToString()));
            builder.Append(obj);
        }
        var xrefAt = Encoding.ASCII.GetByteCount(builder.ToString());
        builder.Append($"xref\n0 {objects.Length + 1}\n");
        builder.Append("0000000000 65535 f \n");
        for (var i = 1; i <= objects.Length; i++)
            builder.Append(offsets[i].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        builder.Append($"trailer << /Size {objects.Length + 1} /Root 1 0 R >>\n");
        builder.Append($"startxref\n{xrefAt}\n%%EOF");
        return Encoding.ASCII.GetBytes(builder.ToString());
    }
}
