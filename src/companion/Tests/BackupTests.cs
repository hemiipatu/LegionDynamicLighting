using System.IO.Compression;
using LegionLightingProfiles.Core;

namespace LegionLightingProfiles.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _app = Directory.CreateTempSubdirectory().FullName;
    private string Profiles => Path.Combine(_app, "profiles");
    private string Folder => Path.Combine(_app, "backups");
    private static readonly DateTimeOffset Monday = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    public BackupTests()
    {
        Directory.CreateDirectory(Profiles);
        File.WriteAllText(Path.Combine(Profiles, "idle.json"), """{ "name": "Idle" }""");
        File.WriteAllText(Path.Combine(Profiles, "shooter.json"), """{ "name": "Shooter", "games": ["shooter.exe"] }""");
        File.WriteAllText(Path.Combine(_app, Backups.SettingsFile), """{ "theme": "dark" }""");
    }

    public void Dispose() => Directory.Delete(_app, recursive: true);

    [Fact]
    public void TheDefaultFolderIsBesideTheProfiles()
    {
        Assert.Equal(Path.Combine(_app, "backups"), Backups.DefaultFolder(Profiles));
        Assert.Equal((Folder, false), Backups.Folder(Profiles, null));
        var chosen = Path.Combine(_app, "elsewhere");
        Assert.Equal((chosen, false), Backups.Folder(Profiles, chosen));
    }

    [Fact]
    public void AFolderThatCannotBeUsedFallsBackToTheDefault()
    {
        var file = Path.Combine(_app, "a-file");
        File.WriteAllText(file, "");
        Assert.Equal((Folder, true), Backups.Folder(Profiles, Path.Combine(file, "below")));
    }

    [Fact]
    public void ABackupHoldsTheProfilesAndSettings()
    {
        var path = Backups.Create(Profiles, _app, Folder, BackupReason.BeforeDelete, "Shooter", "0.2.0", Monday);
        Assert.Equal("backup-" + Monday.ToLocalTime().ToString("yyyy-MM-dd-HHmmss") + ".zip", Path.GetFileName(path));
        var info = Assert.Single(Backups.List(Folder));
        Assert.Equal(BackupReason.BeforeDelete, info.Manifest.Reason);
        Assert.Equal("Shooter", info.Manifest.About);
        Assert.Equal(2, info.Manifest.Profiles);
        Assert.True(info.Manifest.HasSettings);
        Assert.Equal(Backups.Fingerprint(Profiles, _app), info.Manifest.Fingerprint);
        using var zip = ZipFile.OpenRead(path);
        Assert.Equal(["profiles/idle.json", "profiles/shooter.json", "settings.json", "manifest.json"], zip.Entries.Select(e => e.FullName));
    }

    [Fact]
    public void DailyBackupsOnlyWhenSomethingChanged()
    {
        Assert.NotNull(Backups.Daily(Profiles, _app, Folder, 30, now: Monday));
        Assert.Null(Backups.Daily(Profiles, _app, Folder, 30, now: Monday.AddHours(3)));   // same day
        Assert.Null(Backups.Daily(Profiles, _app, Folder, 30, now: Monday.AddDays(1)));    // nothing changed
        File.WriteAllText(Path.Combine(Profiles, "idle.json"), """{ "name": "Idle", "base": "#FF0000" }""");
        Assert.Null(Backups.Daily(Profiles, _app, Folder, 30, now: Monday.AddHours(4)));   // changed, but already one today
        Assert.NotNull(Backups.Daily(Profiles, _app, Folder, 30, now: Monday.AddDays(1)));
        Assert.Equal(2, Backups.List(Folder).Count);
    }

    [Fact]
    public void KeepsOnlyTheNewestCopies()
    {
        for (var day = 0; day < 5; day++)
            Backups.Create(Profiles, _app, Folder, BackupReason.Manual, now: Monday.AddDays(day));
        File.WriteAllText(Path.Combine(Folder, "notes.zip"), "mine"); // not a backup: never touched
        Assert.Equal(2, Backups.Prune(Folder, 3));
        var kept = Backups.List(Folder);
        Assert.Equal([Monday.AddDays(4), Monday.AddDays(3), Monday.AddDays(2)], kept.Select(b => b.Manifest.Created));
        Assert.True(File.Exists(Path.Combine(Folder, "notes.zip")));
    }

    [Fact]
    public void RestoringPutsBackExactlyTheProfilesAndMaybeTheSettings()
    {
        var path = Backups.Create(Profiles, _app, Folder, BackupReason.Manual, now: Monday);
        File.Delete(Path.Combine(Profiles, "shooter.json"));
        File.WriteAllText(Path.Combine(Profiles, "new.json"), "{}");
        File.WriteAllText(Path.Combine(Profiles, "idle.json"), """{ "name": "Changed" }""");
        File.WriteAllText(Path.Combine(_app, Backups.SettingsFile), """{ "theme": "light" }""");

        Backups.Restore(path, Profiles, _app, settings: false);
        Assert.Equal(["idle.json", "shooter.json"], Directory.GetFiles(Profiles).Select(Path.GetFileName).Order());
        Assert.Contains("Idle", File.ReadAllText(Path.Combine(Profiles, "idle.json")));
        Assert.Contains("light", File.ReadAllText(Path.Combine(_app, Backups.SettingsFile)));

        Backups.Restore(path, Profiles, _app, settings: true);
        Assert.Contains("dark", File.ReadAllText(Path.Combine(_app, Backups.SettingsFile)));
    }

    [Fact]
    public void BackupsFromBeforeTheDataFolderRestoreTheirSettings()
    {
        var path = Path.Combine(_app, "old.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("profiles/idle.json").Open()))
                writer.Write("""{ "name": "Idle" }""");
            using (var writer = new StreamWriter(zip.CreateEntry("editor-settings.json").Open()))
                writer.Write("""{ "theme": "light" }""");
            using (var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                writer.Write("""{ "created": "2026-12-14T09:00:00+00:00", "reason": "Manual", "profiles": 1, "hasSettings": true, "fingerprint": "" }""");
        }
        var data = Path.Combine(_app, "data");
        Backups.Restore(path, Profiles, data, settings: true);
        Assert.Contains("light", File.ReadAllText(Path.Combine(data, "settings.json")));
    }

    [Fact]
    public void RestoringWritesNothingOutsideTheProfilesFolder()
    {
        var evil = Path.Combine(_app, "evil.zip");
        using (var zip = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "manifest.json", "profiles/../escaped.json", "profiles/sub/deep.json", "profiles/ok.json", "other.json" })
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write("{}");
            }
        }
        Backups.Restore(evil, Profiles, _app, settings: true);
        Assert.Equal(["ok.json"], Directory.GetFiles(Profiles).Select(Path.GetFileName));
        Assert.False(File.Exists(Path.Combine(_app, "escaped.json")));
        Assert.False(File.Exists(Path.Combine(_app, "other.json")));
        Assert.Empty(Directory.GetDirectories(Profiles));
    }

    [Fact]
    public void OtherZipFilesAreNotBackups()
    {
        var other = Path.Combine(_app, "other.zip");
        using (var zip = ZipFile.Open(other, ZipArchiveMode.Create))
            zip.CreateEntry("profiles/x.json");
        Assert.Null(Backups.Read(other));
        Assert.Throws<InvalidDataException>(() => Backups.Restore(other, Profiles, _app, false));
        Assert.Equal(2, Directory.GetFiles(Profiles).Length);
    }

    [Fact]
    public void TheBackupBeingRestoredIsNotPruned()
    {
        // Restoring the oldest: the backup made first would otherwise push it past the number kept.
        var oldest = Backups.Create(Profiles, _app, Folder, BackupReason.Manual, now: Monday);
        var middle = Backups.Create(Profiles, _app, Folder, BackupReason.Manual, now: Monday.AddDays(1));
        File.Delete(Path.Combine(Profiles, "shooter.json"));
        Backups.Create(Profiles, _app, Folder, BackupReason.BeforeRestore, now: Monday.AddDays(2));
        Assert.Equal(1, Backups.Prune(Folder, 1, except: oldest));
        Assert.False(File.Exists(middle));
        Backups.Restore(oldest, Profiles, _app, settings: false);
        Assert.True(File.Exists(Path.Combine(Profiles, "shooter.json")));
        Assert.Equal(1, Backups.Prune(Folder, 1)); // afterwards it goes as usual
        Assert.False(File.Exists(oldest));
    }

    [Fact]
    public void AnExportCutShortDoesNotStopTheNext()
    {
        var file = Path.Combine(_app, "export.zip");
        File.WriteAllText(file + ".tmp", "half of an earlier one");
        Backups.Create(Profiles, _app, file, BackupReason.Export);
        Assert.Equal(2, Backups.Read(file)!.Profiles);
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public void AnExportThatFailsLeavesNothingBehind()
    {
        var file = Path.Combine(_app, "export.zip");
        Directory.CreateDirectory(file); // in the way of the finished file
        Assert.ThrowsAny<Exception>(() => Backups.Create(Profiles, _app, file, BackupReason.Export));
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public void ExportsGoToTheFileChosen()
    {
        var file = Path.Combine(_app, "move", "my-lighting.zip");
        Assert.Equal(file, Backups.Create(Profiles, _app, file, BackupReason.Export));
        Assert.Equal(BackupReason.Export, Backups.Read(file)!.Reason);
    }

    [Fact]
    public void OlderSettingsFilesBackUp()
    {
        var settings = EditorSettings.Load(_app);
        Assert.True(settings.BackUpAutomatically);
        Assert.Equal(30, settings.CopiesToKeep);
        Assert.Null(settings.BackupFolder);
    }
}
