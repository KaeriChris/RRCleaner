using System.ComponentModel;
using CleanerChan.Core.Analysis;

namespace CleanerChan.Core.Cleaning;

internal static class WindowsErrors
{
    public static SkipReason ToReason(Win32Exception error) => error.NativeErrorCode switch
    {
        2 or 3 => SkipReason.Missing, // ERROR_FILE_NOT_FOUND, ERROR_PATH_NOT_FOUND
        32 or 1224 => SkipReason.InUse, // ERROR_SHARING_VIOLATION, ERROR_USER_MAPPED_FILE
        145 => SkipReason.NotEmpty, // ERROR_DIR_NOT_EMPTY
        267 => SkipReason.Changed, // ERROR_DIRECTORY: a file took the place of a folder
        _ => SkipReason.Refused,
    };
}
