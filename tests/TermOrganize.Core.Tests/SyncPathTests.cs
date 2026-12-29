// Copyright (C) 2026 Term Organize contributors.
// SPDX-License-Identifier: AGPL-3.0-only

using TermOrganize.Core;

namespace TermOrganize.Core.Tests;

public sealed class SyncPathTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;
    private string Folder => Path.Combine(_directory, "sync");
    private string Outside => Path.Combine(_directory, "outside");

    [Theory]
    [InlineData("..")]
    [InlineData("one/two")]
    [InlineData(@"one\two")]
    [InlineData("C:drive")]
    [InlineData("stream:part")]
    [InlineData("nul")]
    [InlineData("COM1.info")]
    [InlineData("Lpt9")]
    public void InvalidMetadataNameStopsBeforeMergeOrWrite(string name)
    {
        var metadata = new CloudSyncMetadata();
        var key = new CloudSyncKey(CloudSyncRecordType.SavedCourse, name);
        metadata.RecordSaved(key, "previous", null);
        Assert.Throws<InvalidDataException>(() => CloudSyncFolder.Synchronize(Folder, new UserData(), metadata));
        Assert.False(metadata.HasObservedLocalData);
        Assert.True(metadata.Records[key].IsKnownInICloud);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public void OnlyNamedTypeFoldersParticipateAndNormalKeysStillRoundTrip()
    {
        var course = new SavedCourse { TermCode = "202710", Key = new CourseKey("CS", "3000") };
        var data = new UserData { Saved = [course] };
        CloudSyncFolder.Synchronize(Folder, data, new CloudSyncMetadata());
        var directory = Path.Combine(Folder, "SavedCourse");
        Assert.True(File.Exists(Path.Combine(directory, "202710%7CCS%203000.json")));
        var copy = CloudSyncFolder.Synchronize(Folder, new UserData(), new CloudSyncMetadata());
        Assert.Equal(course.Id, Assert.Single(copy.Saved).Id);

        Directory.Move(directory, Path.Combine(Folder, ((int)CloudSyncRecordType.SavedCourse).ToString()));
        Assert.Empty(CloudSyncFolder.Synchronize(Folder, new UserData(), new CloudSyncMetadata()).Saved);
    }

    [Theory]
    [InlineData("first%2Fsecond.json")]
    [InlineData("first%5Csecond.json")]
    [InlineData("%70references.json")]
    public void NoncanonicalRemoteFileDoesNotCountAsDeletion(string fileName)
    {
        var metadata = new CloudSyncMetadata();
        var data = CloudSyncFolder.Synchronize(Folder, new UserData(), metadata);
        var directory = Path.Combine(Folder, "Preferences");
        File.Move(Path.Combine(directory, "preferences.json"), Path.Combine(directory, fileName));
        var previous = metadata.LastSyncDate;
        Assert.Throws<InvalidDataException>(() => CloudSyncFolder.Synchronize(Folder, data, metadata));
        Assert.Equal(previous, metadata.LastSyncDate);
        Assert.True(metadata.Records[CloudSyncKey.Preferences].IsKnownInICloud);
    }

    [SkippableTheory]
    [InlineData("root")]
    [InlineData("ancestor")]
    [InlineData("type")]
    public void LinkedDirectoryCannotRedirectSync(string location)
    {
        Directory.CreateDirectory(Outside);
        var link = location == "type" ? Path.Combine(Folder, "Preferences") : Folder;
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        MakeLink(() => Directory.CreateSymbolicLink(link, Outside));
        var folder = location == "ancestor" ? Path.Combine(link, "child") : Folder;
        Assert.Throws<IOException>(() => CloudSyncFolder.Synchronize(folder, new UserData(), new CloudSyncMetadata()));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Outside));
    }

    [Fact]
    public void StagingNeverReusesAnExistingFile()
    {
        var path = Path.Combine(_directory, "metadata.json");
        File.WriteAllText(path + ".tmp", "existing");
        Assert.Throws<IOException>(() => CloudSyncFolder.SaveMetadata(new CloudSyncMetadata(), path));
        Assert.Equal("existing", File.ReadAllText(path + ".tmp"));
        Assert.False(File.Exists(path));
    }

    [SkippableTheory]
    [InlineData("preferences.json")]
    [InlineData("preferences.json.tmp")]
    public void LinkedRecordAndStagingFileAreRefused(string name)
    {
        var directory = Directory.CreateDirectory(Path.Combine(Folder, "Preferences"));
        File.WriteAllText(Outside, "unchanged");
        MakeLink(() => File.CreateSymbolicLink(Path.Combine(directory.FullName, name), Outside));
        var metadata = new CloudSyncMetadata();
        Assert.Throws<IOException>(() => CloudSyncFolder.Synchronize(Folder, new UserData(), metadata));
        Assert.Null(metadata.LastSyncDate);
        Assert.Equal("unchanged", File.ReadAllText(Outside));
    }

    [SkippableFact]
    public void LocalMetadataMustAlsoUseAnUnlinkedDirectory()
    {
        Directory.CreateDirectory(Outside);
        MakeLink(() => Directory.CreateSymbolicLink(Folder, Outside));
        var path = Path.Combine(Folder, "metadata.json");
        Assert.Throws<IOException>(() => CloudSyncFolder.LoadMetadata(path));
        Assert.Throws<IOException>(() => CloudSyncFolder.SaveMetadata(new CloudSyncMetadata(), path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Outside));
    }

    private static void MakeLink(Action create)
    {
        try { create(); }
        catch (Exception error) when (OperatingSystem.IsWindows()
            && (error is UnauthorizedAccessException || (error.HResult & 0xffff) == 1314))
        {
            Skip.If(true, "Creating symbolic links requires permission on this Windows host.");
        }
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
