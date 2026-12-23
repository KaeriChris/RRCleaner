using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Cleaning;

/// <summary>Test T1 from docs/loeschregeln.md. Only compares paths and never opens a target.</summary>
public class TargetRulesTests
{
    private readonly TargetRules _rules = new(isSupportedDrive: _ => true);

    public static TheoryData<string> ForbiddenTargets()
    {
        var windows = KnownFolder.GetPath(KnownFolder.Windows);
        var profile = KnownFolder.GetPath(KnownFolder.Profile);
        var local = KnownFolder.GetPath(KnownFolder.LocalAppData);
        var roaming = KnownFolder.GetPath(KnownFolder.RoamingAppData);
        return
        [
            @"C:\", @"D:\", @"C:\Users", @"C:\Recovery", @"c:\config.msi\a", @"D:\System Volume Information", @"C:\EFI\x",
            windows, windows.ToUpperInvariant(), $@"{windows}\System32", $@"{windows}\system32\drivers", $@"{windows}\WinSxS\Temp",
            $@"{windows}\Installer", $@"{windows}\SysWOW64\a", $@"{windows}\servicing", $@"{windows}\assembly\temp",
            $@"{windows}\Fonts", $@"{windows}\Boot",
            KnownFolder.GetPath(KnownFolder.ProgramFiles), KnownFolder.GetPath(KnownFolder.ProgramFilesX86),
            KnownFolder.GetPath(KnownFolder.ProgramData),
            profile, $@"{profile}\AppData", local, KnownFolder.GetPath(KnownFolder.LocalAppDataLow), roaming,
            $@"{profile}\Desktop", $@"{profile}\Documents\Projekt", $@"{profile}\Downloads", $@"{profile}\Pictures",
            $@"{profile}\Music", $@"{profile}\Videos", $@"{profile}\Saved Games\x",
            $@"{profile}\.ssh", $@"{local}\Temp\.gnupg",
            $@"{roaming}\Microsoft", $@"{roaming}\Microsoft\Protect", $@"{local}\Microsoft\Vault\x",
            $@"{local}\Microsoft\Credentials", $@"{roaming}\Microsoft\Crypto\RSA",
            @"C:\Users\SomeoneElse\AppData\Local\Temp", @"C:\Users\Public\Documents",
            Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
            $@"{local}\Temp\..", $@"{local}\Temp\..\Microsoft", $@"{local}\\Temp", $@"{local}\Temp\", $@"{local}\Temp:x",
        ];
    }

    [Theory]
    [MemberData(nameof(ForbiddenTargets))]
    public void Forbidden_targets_are_refused(string path) =>
        Assert.Equal(SkipReason.Protected, _rules.CheckTarget(new TargetPlace(path)));

    [Theory]
    [InlineData(@"\\server\share\Temp")]
    [InlineData(@"\\?\C:\Temp")]
    [InlineData("Temp")]
    [InlineData("")]
    public void Only_drives_are_allowed(string path) =>
        Assert.Equal(SkipReason.UnsupportedDrive, _rules.CheckTarget(new TargetPlace(path)));

    [Fact]
    public void Real_targets_are_allowed()
    {
        var local = KnownFolder.GetPath(KnownFolder.LocalAppData);
        var roaming = KnownFolder.GetPath(KnownFolder.RoamingAppData);

        Assert.Null(_rules.CheckTarget(new TargetPlace($@"{local}\Temp")));
        Assert.Null(_rules.CheckTarget(new TargetPlace($@"{local}\Microsoft\Edge\User Data\Default\Cache")));
        Assert.Null(_rules.CheckTarget(new TargetPlace($@"{local}\Mozilla\Firefox\Profiles\x.default-release\cache2")));
        Assert.Null(_rules.CheckTarget(new TargetPlace($@"{roaming}\Opera Software\Opera Stable\Default\Code Cache")));
        Assert.Null(new TargetRules().CheckTarget(new TargetPlace($@"{local}\Temp")));
    }

    [Fact]
    public void Single_files_are_allowed_in_folders_that_are_no_targets_themselves()
    {
        var windows = KnownFolder.GetPath(KnownFolder.Windows);

        Assert.Null(_rules.CheckTarget(new TargetPlace(windows, "MEMORY.DMP")));
        Assert.Equal(SkipReason.Protected, _rules.CheckTarget(new TargetPlace(windows, @"System32\ntdll.dll")));
        Assert.Equal(SkipReason.Protected, _rules.CheckTarget(new TargetPlace(windows, "")));
        Assert.Equal(SkipReason.Protected, _rules.CheckTarget(new TargetPlace($@"{windows}\System32", "MEMORY.DMP")));
        Assert.Equal(SkipReason.Protected, _rules.CheckTarget(new TargetPlace(windows, "NTUSER.DAT")));
        Assert.Equal(SkipReason.Protected, _rules.CheckTarget(new TargetPlace(@"C:\Users\SomeoneElse", "a.dmp")));
    }

    // C3
    [Fact]
    public void Targets_of_the_helper_are_allowed_and_never_in_a_profile()
    {
        var targets = FolderTarget.OfSystem(SystemFolders.OfThisComputer());

        Assert.Equal(SystemTargets.All, targets.Select(target => target.Id));
        Assert.All(targets, target =>
            Assert.Equal(TimeSpan.FromDays(target.Id == SystemTargets.Updates ? 7 : 1), target.MinimumAge));
        Assert.All(targets.SelectMany(target => target.GetPlaces()), place =>
        {
            Assert.Null(_rules.CheckTarget(place));
            Assert.False(TargetRules.IsWithin(place.Folder, KnownFolder.GetPath(KnownFolder.UserProfiles)));
        });
    }

    [Theory]
    [InlineData(@"C:\Windows\Temp", @"C:\Windows\Temp", true)]
    [InlineData(@"c:\windows\TEMP\a", @"C:\Windows\Temp", true)]
    [InlineData(@"C:\Windows\Temp2", @"C:\Windows\Temp", false)]
    [InlineData(@"C:\Windows", @"C:\", true)]
    public void Folders_are_compared_at_their_borders(string path, string folder, bool expected) =>
        Assert.Equal(expected, TargetRules.IsWithin(path, folder));
}
