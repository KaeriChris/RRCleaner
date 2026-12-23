using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace CleanerChan.Core.Tests.Cleaning;

/// <summary>
/// The compiler rejects forbidden .NET methods, see src/BannedSymbols.txt. It cannot do that for functions of Windows,
/// because the program would declare them itself. So this test searches the source code.
/// </summary>
public partial class ForbiddenCallsTests
{
    [Fact]
    public void Product_code_uses_no_forbidden_functions_of_Windows()
    {
        var source = Path.GetFullPath(Path.Join(Path.GetDirectoryName(GetThisFile()), @"..\..\..\src"));
        var files = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal)).ToList();

        Assert.Contains(files, file => file.EndsWith("FolderCleaner.cs", StringComparison.Ordinal));
        Assert.All(files, file => Assert.DoesNotMatch(ForbiddenNames(), File.ReadAllText(file)));

        // Only the wrapper that opens items relative to their folder may mark them for deletion.
        Assert.EndsWith("OpenItem.cs", Assert.Single(files, file => File.ReadAllText(file)
            .Contains("SetFileInformationByHandle(", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DeleteFileW(path)")]
    [InlineData("EntryPoint = \"RemoveDirectoryW\"")]
    [InlineData("SHFileOperation(ref x)")]
    [InlineData("IFileOperation operation")]
    [InlineData("MoveFileExW(a, 0, 4)")]
    [InlineData("SeBackupPrivilege")]
    [InlineData("NtSetInformationFile(handle)")]
    [InlineData("const int FileDispositionInfoEx = 21")]
    [InlineData("Process.Start(\"cmd\", \"/c del\")")]
    [InlineData("Process.Start(@\"C:\\Windows\\System32\\CMD.exe\")")]
    [InlineData("\"powershell.exe\"")]
    public void The_search_finds_forbidden_functions(string code) => Assert.Matches(ForbiddenNames(), code);

    [GeneratedRegex(
        @"\b(Nt|Zw)?DeleteFile(A|W|2|Transacted[AW])?\b|\bRemoveDirectory|\bSHFileOperation|\bIFileOperation|\bMoveFile"
        + @"|\bReplaceFile|\bSetFileAttributes|\bTerminateProcess|\bSe(Backup|Restore|TakeOwnership)Privilege"
        + @"|MOVEFILE_DELAY|DELETE_ON_CLOSE|\b(Nt|Zw)SetInformationFile|\bFileDispositionInfo(rmation)?Ex"
        + @"|""([^""\r\n]*[\\/])?(?i:cmd|powershell|pwsh)(?i:\.exe)?[ ""]")]
    private static partial Regex ForbiddenNames();

    private static string GetThisFile([CallerFilePath] string path = "") => path;
}
