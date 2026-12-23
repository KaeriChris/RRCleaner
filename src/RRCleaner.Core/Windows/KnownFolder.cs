using System.Runtime.InteropServices;

namespace RRCleaner.Core.Windows;

/// <summary>
/// Asks Windows where its folders are. Environment variables would be no safe source, because any program of the
/// user can change them. Environment.GetFolderPath falls back to them on errors.
/// </summary>
internal static partial class KnownFolder
{
    public static readonly Guid Windows = new("F38BF404-1D43-42F2-9305-67DE0B28FC23");
    public static readonly Guid ProgramFiles = new("905E63B6-C1BF-494E-B29C-65B732D3D21A");
    public static readonly Guid ProgramFilesX86 = new("7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E");
    public static readonly Guid ProgramData = new("62AB5D82-FDC1-4DC3-A9DD-070D1D495D97");
    public static readonly Guid UserProfiles = new("0762D272-C50A-4BB0-A382-697DCD729B80");
    public static readonly Guid Profile = new("5E6C858F-0E22-4760-9AFE-EA3317B67173");
    public static readonly Guid LocalAppData = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
    public static readonly Guid LocalAppDataLow = new("A520A1A4-1780-4FF6-BD18-167343C5AF16");
    public static readonly Guid RoamingAppData = new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D");
    public static readonly Guid Desktop = new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641");
    public static readonly Guid Documents = new("FDD39AD0-238F-46AF-ADB4-6C85480369C7");
    public static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    public static readonly Guid Pictures = new("33E28130-4E1E-4676-835A-98395C3BC3BB");
    public static readonly Guid Music = new("4BD8D571-6D19-48D3-BE97-422220080E43");
    public static readonly Guid Videos = new("18989B1D-99B5-455B-841C-AB7C74E4DDFC");
    public static readonly Guid SavedGames = new("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4");
    public static readonly Guid OneDrive = new("A52BBA46-E9E1-435F-B3D9-28DAA648C0F6");

    // Returns the path even if the folder does not exist or cannot be reached at the moment. An account that has never
    // been used lacks some of them.
    private const uint DoNotVerify = 0x4000;

    /// <summary>The folder itself may be missing.</summary>
    /// <exception cref="IOException">Windows does not know the path.</exception>
    public static string GetPath(Guid id) =>
        FindPath(id) ?? throw new IOException($"Windows does not know the folder {id}.");

    /// <summary>Returns null if this computer has no such folder.</summary>
    public static string? FindPath(Guid id)
    {
        var result = SHGetKnownFolderPath(id, DoNotVerify, 0, out var path);
        var text = Take(path);
        return result >= 0 && !string.IsNullOrEmpty(text) ? text : null;
    }

    private static string? Take(nint path)
    {
        var text = Marshal.PtrToStringUni(path);
        Marshal.FreeCoTaskMem(path);
        return text;
    }

    [LibraryImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHGetKnownFolderPath(in Guid folderId, uint flags, nint token, out nint path);
}
