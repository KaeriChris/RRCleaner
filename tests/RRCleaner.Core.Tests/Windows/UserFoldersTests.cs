using RRCleaner.Core.Analysis;
using RRCleaner.Core.Cleaning;
using RRCleaner.Core.Windows;
using Xunit;

namespace RRCleaner.Core.Tests.Windows;

// Changes environment variables of the whole process, so no other test may run at the same time.
[CollectionDefinition(nameof(UserFoldersTests), DisableParallelization = true)]
[Collection(nameof(UserFoldersTests))]
public class UserFoldersTests
{
    [Fact]
    public void Ignores_environment_variables()
    {
        string[] variables =
        [
            "TEMP", "TMP", "LOCALAPPDATA", "APPDATA", "USERPROFILE", "windir", "SystemRoot", "SystemDrive", "ProgramData",
            "ALLUSERSPROFILE", "PUBLIC",
        ];
        var before = UserFolders.OfCurrentUser();
        var system = SystemFolders.OfThisComputer();
        var original = variables.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in variables)
            {
                Environment.SetEnvironmentVariable(name, @"C:\Elsewhere");
            }

            var after = UserFolders.OfCurrentUser();

            Assert.Equal(before.LocalAppData, after.LocalAppData);
            Assert.Equal(before.RoamingAppData, after.RoamingAppData);
            Assert.Equal(system, SystemFolders.OfThisComputer());
            Assert.EndsWith(@"\AppData\Local", after.LocalAppData, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith(@"\AppData\Roaming", after.RoamingAppData, StringComparison.OrdinalIgnoreCase);

            // T14 from docs/loeschregeln.md
            var temp = FolderTarget.OfUser(after).Single(target => target.Id == "user.temp");
            Assert.Equal([Path.Join(before.LocalAppData, "Temp")], temp.GetFolders());
            Assert.Equal(SkipReason.Protected, new TargetRules().CheckTarget(new TargetPlace(system.Windows)));
        }
        finally
        {
            foreach (var (name, value) in original)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}
