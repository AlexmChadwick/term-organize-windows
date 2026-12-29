// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using System.Text;
using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public sealed class ImportSizeTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;
    private string Export => Path.Combine(_directory, "export.json");
    private string Local => Path.Combine(_directory, "local.json");

    [Fact]
    public void OversizeExportLeavesMemoryDiskBackupAndCallbacksAlone()
    {
        var store = new UserDataStore(Local);
        store.CreatePlan("Keep", "202710");
        store.CreatePlan("Also keep", "202730");
        var live = File.ReadAllBytes(Local);
        var backup = File.ReadAllBytes(Local + ".bak");
        var changes = 0;
        store.DidChange = store.OnPlansChanged = () => changes++;
        using (var file = File.Create(Export))
            file.SetLength(UserDataStore.MaxImportBytes + 1L);

        Assert.Throws<InvalidDataException>(() => store.ImportReplacing(Export));

        Assert.Equal(0, changes);
        Assert.Equal(2, store.Plans.Count);
        Assert.Equal(live, File.ReadAllBytes(Local));
        Assert.Equal(backup, File.ReadAllBytes(Local + ".bak"));
    }

    [Fact]
    public void AcceptsAnExportExactlyAtTheLimitIncludingTheUtf8Preamble()
    {
        var source = new UserDataStore(Path.Combine(_directory, "source.json"));
        source.CreatePlan("Round trip", "202710");
        source.ExportTo(Export);
        var json = File.ReadAllText(Export);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var spaces = UserDataStore.MaxImportBytes - encoding.GetByteCount(json) - encoding.GetPreamble().Length;
        File.WriteAllText(Export, json + new string(' ', spaces), encoding);

        new UserDataStore(Local).ImportReplacing(Export);

        Assert.Equal("Round trip", Assert.Single(new UserDataStore(Local).Plans).Name);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
