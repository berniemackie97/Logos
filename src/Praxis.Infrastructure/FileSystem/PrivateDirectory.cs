using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Praxis.Infrastructure.FileSystem;

/// <summary>
/// Directories only their owner can use. On Unix that is mode 0700. On Windows it is a protected DACL
/// (no inherited entries) that grants only the current user, SYSTEM and Administrators, set when the
/// directory is created and checked again before anything is trusted in it. Where the owner-only
/// property cannot be established the caller is refused; there is no weaker fallback.
/// </summary>
public static class PrivateDirectory
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Creates the directory, or tightens one this call just created, so only its owner can use it.</summary>
    public static void Create(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            CreateWindows(path);
            return;
        }

        Directory.CreateDirectory(path, OwnerOnly);
        File.SetUnixFileMode(path, OwnerOnly);
    }

    /// <summary>Throws unless the existing directory is a real, owner-only directory.</summary>
    public static void Require(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("A private directory must be an existing absolute directory, not a link.");
        }

        if (OperatingSystem.IsWindows())
        {
            RequireWindows(path, file: false);
        }
        else
        {
            if ((File.GetUnixFileMode(path) & ~OwnerOnly) != 0)
            {
                throw new UnauthorizedAccessException("A private directory must be private to its owner.");
            }

            RequireCurrentUserOwns(path);
        }
    }

    /// <summary>Throws unless the file or directory itself (not what a link points at) belongs to the current user. Unix only.</summary>
    internal static void RequireCurrentUserOwns(string path)
    {
        try
        {
            if (OwnerOf(path) != GetEffectiveUserId())
            {
                throw new UnauthorizedAccessException("Private storage must belong to the user running Logos.");
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // Ownership cannot be read on this platform, which is refused rather than assumed.
            throw new PlatformNotSupportedException("This platform cannot report who owns a file.", exception);
        }
    }

    /// <summary>struct stat on macOS has st_uid at 16; struct statx on Linux has stx_uid at 20.</summary>
    private static uint OwnerOf(string path)
    {
        byte[] buffer = new byte[512];
        if (OperatingSystem.IsMacOS())
        {
            return LinkStatus(path, buffer) == 0 ? BitConverter.ToUInt32(buffer, 16) : throw new IOException($"Ownership could not be read (error {Marshal.GetLastPInvokeError()}).");
        }

        const int currentDirectory = -100, doNotFollowLinks = 0x100;
        const uint basicStats = 0xfff;
        return ExtendedStatus(currentDirectory, path, doNotFollowLinks, basicStats, buffer) == 0
            ? BitConverter.ToUInt32(buffer, 20) : throw new IOException($"Ownership could not be read (error {Marshal.GetLastPInvokeError()}).");
    }

    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    private static extern int LinkStatus([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] buffer);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int ExtendedStatus(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, [Out] byte[] buffer);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();

    /// <summary>Throws unless the existing file is a regular file, not a link, and only its owner can use it.</summary>
    public static void RequireFile(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("A private file must be an existing absolute file, not a link.");
        }

        if (OperatingSystem.IsWindows())
        {
            RequireWindows(path, file: true);
        }
        else
        {
            if ((File.GetUnixFileMode(path) & ~(UnixFileMode.UserRead | UnixFileMode.UserWrite)) != 0)
            {
                throw new UnauthorizedAccessException("A private file must be private to its owner.");
            }

            RequireCurrentUserOwns(path);
        }
    }

    /// <summary>The sidecars SQLite keeps beside a database, checked like the database itself when they exist.</summary>
    public static void RequireDatabase(string path)
    {
        RequireFile(path);
        foreach (string sidecar in new[] { path + "-wal", path + "-shm", path + "-journal" })
        {
            if (File.Exists(sidecar))
            {
                RequireFile(sidecar);
            }
        }
    }

    /// <summary>The identifiers the Windows check accepts: the current user, SYSTEM and Administrators.</summary>
    [SupportedOSPlatform("windows")]
    internal static IReadOnlyList<SecurityIdentifier> PermittedWindowsPrincipals() =>
    [
        WindowsIdentity.GetCurrent().User ?? throw new UnauthorizedAccessException("The current user has no security identifier."),
        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
        new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)
    ];

    [SupportedOSPlatform("windows")]
    private static void CreateWindows(string path)
    {
        DirectoryInfo directory = Directory.CreateDirectory(path);
        SecurityIdentifier user = PermittedWindowsPrincipals()[0];
        DirectorySecurity security = new();
        // Protected, with nothing inherited from the parent; the three principals and nobody else.
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (SecurityIdentifier principal in PermittedWindowsPrincipals())
        {
            security.AddAccessRule(new FileSystemAccessRule(principal, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }

        security.SetOwner(user);
        directory.SetAccessControl(security);
        RequireWindows(path, file: false);
    }

    [SupportedOSPlatform("windows")]
    private static void RequireWindows(string path, bool file)
    {
        FileSystemSecurity security = file
            ? new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)
            : new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        IReadOnlyList<SecurityIdentifier> permitted = PermittedWindowsPrincipals();

        // A file inherits from its private directory; only the directory itself must break from its parent.
        if (!file && !security.AreAccessRulesProtected)
        {
            throw new UnauthorizedAccessException("A private directory must not inherit permissions from its parent.");
        }

        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !permitted.Contains(owner))
        {
            throw new UnauthorizedAccessException("A private directory must be owned by its user, SYSTEM or Administrators.");
        }

        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType == AccessControlType.Allow && !permitted.Contains((SecurityIdentifier)rule.IdentityReference))
            {
                throw new UnauthorizedAccessException("A private directory grants access to someone other than its owner.");
            }
        }
    }
}
