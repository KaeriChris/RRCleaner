using CleanerChan.Core.Analysis;
using CleanerChan.Core.Cleaning;
using CleanerChan.Core.Windows;
using Xunit;

namespace CleanerChan.Core.Tests.Windows;

// Changes environment variables of the whole process, so no other test may run at the same time.
[CollectionDefinition(nameof(UserFoldersTests), DisableParallelization = true)]
[Collection(nameof(UserFoldersTests))]
public class UserFoldersTests
{
    [Fact]
    public void Ignores_environment_variables()
    {
        string[] variables = ["TEMP", "TMP", "LOCALAPPDATA", "APPDATA", "USERPROFILE", "windir"];
        var before = UserFolders.OfCurrentUser();
        var windows = KnownFolder.GetPath(KnownFolder.Windows);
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
            Assert.EndsWith(@"\AppData\Local", after.LocalAppData, StringComparison.OrdinalIgnoreCase);
            Assert.EndsWith(@"\AppData\Roaming", after.RoamingAppData, StringComparison.OrdinalIgnoreCase);

            // T14 from docs/loeschregeln.md
            var temp = FolderTarget.OfUser(after).Single(target => target.Id == "user.temp");
            Assert.Equal([Path.Join(before.LocalAppData, "Temp")], temp.GetFolders());
            Assert.Equal(SkipReason.Protected, new TargetRules().CheckTarget(windows));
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
