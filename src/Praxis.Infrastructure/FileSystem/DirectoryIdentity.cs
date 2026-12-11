using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Praxis.Infrastructure.FileSystem;

/// <summary>
/// The file system's own identity of a directory, used to tell the folder the owner approved from
/// one that replaced it. It is the device, the file's own number and its birth time, so a directory
/// that was deleted and recreated differs even where numbers are reused, and changing its contents
/// does not change it. A link is identified as itself, not as its target.
/// <para>
/// An identity is only ever returned when all of that can be established. A platform, kernel or file
/// system that cannot supply it (for example a Linux file system without birth time, or a network
/// share without file IDs) yields no identity at all rather than a weaker one, and callers must treat
/// "no identity" as "cannot be verified".
/// </para>
/// </summary>
public static class DirectoryIdentity
{
    /// <summary>The identity, or null when it cannot be established completely (see the type remarks).</summary>
    public static string? TryRead(string path)
    {
        try
        {
            return Directory.Exists(path) ? Read(path) : null;
        }
        catch (Exception exception) when (exception is IOException or PlatformNotSupportedException)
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

        try
        {
            if (OperatingSystem.IsWindows())
            {
                return ReadWindows(path);
            }

            // Large enough for struct stat (macOS) and struct statx (Linux).
            byte[] buffer = new byte[512];
            if (OperatingSystem.IsMacOS())
            {
                return LinkStatus(path, buffer) == 0 ? FromStat(buffer) : throw Failure(path);
            }

            const int currentDirectory = -100, doNotFollowLinks = 0x100;
            const uint basicStatsAndBirthTime = 0xfff;
            return ExtendedStatus(currentDirectory, path, doNotFollowLinks, basicStatsAndBirthTime, buffer) == 0
                ? FromStatx(buffer) : throw Failure(path);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new PlatformNotSupportedException("This platform cannot report directory identity.", exception);
        }
    }

    /// <summary>struct stat on macOS: dev_t (int32) at 0, ino_t (uint64) at 8, st_birthtimespec at 80.</summary>
    internal static string FromStat(byte[] buffer) =>
        $"{BitConverter.ToInt32(buffer, 0)}:{BitConverter.ToUInt64(buffer, 8)}:{BitConverter.ToInt64(buffer, 80)}.{BitConverter.ToInt64(buffer, 88)}";

    /// <summary>
    /// struct statx on Linux: stx_mask at 0, stx_ino at 32, stx_btime at 80, stx_dev_major at 136 and
    /// stx_dev_minor at 140. Inode numbers are reused once a directory is deleted, so a file system that
    /// does not report a birth time cannot prove a folder was not replaced and gets no identity.
    /// </summary>
    internal static string FromStatx(byte[] buffer)
    {
        const uint hasBirthTime = 0x800;
        return (BitConverter.ToUInt32(buffer, 0) & hasBirthTime) != 0
            ? $"{BitConverter.ToUInt32(buffer, 136)}:{BitConverter.ToUInt32(buffer, 140)}:{BitConverter.ToUInt64(buffer, 32)}:" +
              $"{BitConverter.ToInt64(buffer, 80)}.{BitConverter.ToUInt32(buffer, 88)}"
            : throw new IOException("This file system does not report a directory birth time, so a replaced folder cannot be detected.");
    }

    private static IOException Failure(string path) =>
        new($"The directory identity could not be read (error {Marshal.GetLastPInvokeError()}): {path}");

    private static string ReadWindows(string path)
    {
        const uint shareAll = 7, openExisting = 3, backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        const int fileIdInfo = 18;
        // The link itself, not its target, is what is opened.
        using SafeFileHandle handle = CreateFile(path, 0, shareAll, IntPtr.Zero, openExisting, backupSemantics | openReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw Failure(path);
        }

        // FILE_ID_INFO: a 64-bit volume serial and a 128-bit file ID. On NTFS the ID carries the file's
        // sequence number, so a reused slot has a different ID; ReFS IDs are unique.
        byte[] id = new byte[24];
        // BY_HANDLE_FILE_INFORMATION: thirteen 32-bit fields; the creation time is fields 1 and 2.
        uint[] information = new uint[13];
        return FileInformationEx(handle, fileIdInfo, id, (uint)id.Length) && FileInformation(handle, information)
            ? $"{BitConverter.ToUInt64(id, 0)}:{Convert.ToHexString(id, 8, 16)}:{information[2]:x8}{information[1]:x8}"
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

    [DllImport("kernel32", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FileInformationEx(SafeFileHandle handle, int informationClass, [Out] byte[] buffer, uint size);
}
