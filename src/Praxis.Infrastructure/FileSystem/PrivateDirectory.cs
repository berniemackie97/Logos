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
            RequireWindows(path);
        }
        else if ((File.GetUnixFileMode(path) & ~OwnerOnly) != 0)
        {
            throw new UnauthorizedAccessException("A private directory must be private to its owner.");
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
        RequireWindows(path);
    }

    [SupportedOSPlatform("windows")]
    private static void RequireWindows(string path)
    {
        DirectorySecurity security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        IReadOnlyList<SecurityIdentifier> permitted = PermittedWindowsPrincipals();
        if (!security.AreAccessRulesProtected)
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
