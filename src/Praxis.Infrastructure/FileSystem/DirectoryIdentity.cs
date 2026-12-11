using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Praxis.Infrastructure.FileSystem;

/// <summary>
/// The file system's own identity of a directory: device and inode on Unix, volume serial and file
/// index on Windows. A directory that was deleted and recreated, or copied, has a different one,
/// and changing the directory's contents does not change it.
/// </summary>
public static class DirectoryIdentity
{
    /// <summary>The identity, or null when the directory cannot be read (it may have just gone).</summary>
    public static string? TryRead(string path)
    {
        try
        {
            return Directory.Exists(path) ? Read(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static string Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Directory.Exists(path))
        {
            throw new DirectoryNotFoundException(path);
        }

        if (OperatingSystem.IsWindows())
        {
            return ReadWindows(path);
        }

        // Large enough for struct stat (macOS) and struct statx (Linux).
        byte[] buffer = new byte[512];
        if (OperatingSystem.IsMacOS())
        {
            // struct stat: dev_t (int32) at 0, ino_t (uint64) at 8, st_birthtimespec at 80.
            return LinkStatus(path, buffer) == 0
                ? $"{BitConverter.ToInt32(buffer, 0)}:{BitConverter.ToUInt64(buffer, 8)}:{BitConverter.ToInt64(buffer, 80)}.{BitConverter.ToInt64(buffer, 88)}"
                : throw Failure(path);
        }

        // struct statx: stx_mask at 0, stx_ino at 32, stx_btime at 80, stx_dev_major at 136, stx_dev_minor at 140.
        // An inode number can be reused once a directory is deleted, so the birth time is part of the
        // identity wherever the file system records one.
        const int currentDirectory = -100, doNotFollowLinks = 0x100;
        const uint basicStatsAndBirthTime = 0xfff;
        const uint hasBirthTime = 0x800;
        if (ExtendedStatus(currentDirectory, path, doNotFollowLinks, basicStatsAndBirthTime, buffer) != 0)
        {
            throw Failure(path);
        }

        string birth = (BitConverter.ToUInt32(buffer, 0) & hasBirthTime) != 0
            ? $"{BitConverter.ToInt64(buffer, 80)}.{BitConverter.ToUInt32(buffer, 88)}" : "-";
        return $"{BitConverter.ToUInt32(buffer, 136)}:{BitConverter.ToUInt32(buffer, 140)}:{BitConverter.ToUInt64(buffer, 32)}:{birth}";
    }

    private static IOException Failure(string path) =>
        new($"The directory identity could not be read (error {Marshal.GetLastPInvokeError()}): {path}");

    private static string ReadWindows(string path)
    {
        const uint shareAll = 7, openExisting = 3, backupSemantics = 0x02000000;
        using SafeFileHandle handle = CreateFile(path, 0, shareAll, IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw Failure(path);
        }

        // BY_HANDLE_FILE_INFORMATION is thirteen 32-bit fields: volume serial at index 7, file index at 11 and 12.
        uint[] information = new uint[13];
        return FileInformation(handle, information)
            ? $"{information[7]}:{information[11]}:{information[12]}"
            : throw Failure(path);
    }

    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    private static extern int LinkStatus([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] buffer);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int ExtendedStatus(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags,
        uint mask, [Out] byte[] buffer);

    [DllImport("kernel32", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FileInformation(SafeFileHandle handle, [Out] uint[] information);
}
