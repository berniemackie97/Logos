using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Praxis.Infrastructure.FileSystem;
using Xunit;

namespace Praxis.Api.Tests.Integration;

public sealed class PrivateStorageTests : IDisposable
{
    private readonly string workspace = FileSystemPaths.Canonicalize(Directory.CreateTempSubdirectory("praxis-private-").FullName);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(workspace, recursive: true);
    }

    [Fact]
    public void ACreatedDirectoryIsAcceptedAndOthersAreNot()
    {
        string created = Path.Combine(workspace, "private");
        PrivateDirectory.Create(created);
        PrivateDirectory.Require(created);

        if (OperatingSystem.IsWindows())
        {
            WidenOnWindows(created);
        }
        else
        {
            File.SetUnixFileMode(created, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead);
        }

        Assert.Throws<UnauthorizedAccessException>(() => PrivateDirectory.Require(created));
    }

    [Fact]
    public void ADirectoryThatInheritsItsParentsPermissionsIsNotPrivateOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string inherited = Path.Combine(workspace, "inherited");
        Directory.CreateDirectory(inherited);
        InheritedIsRefused(inherited);
    }

    [Fact]
    public void ALinkIsNeverAPrivateDirectory()
    {
        string target = Path.Combine(workspace, "target");
        PrivateDirectory.Create(target);
        string link = Path.Combine(workspace, "link");
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException && OperatingSystem.IsWindows())
        {
            return; // creating links needs a privilege this account may not have
        }

        Assert.Throws<InvalidDataException>(() => PrivateDirectory.Require(link));
    }

    [Fact]
    public async Task EveryFileTheGrantStoreAndCatalogLeaveBehindIsPrivateOnUnix()
    {
        await using ComponentHarness harness = await ComponentHarness.CreateAsync(("a.md", "heron launch lime\n"));
        await harness.StartAsync();
        await harness.PairAsync("a.md");
        await harness.StopAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        string[] entries = [.. Directory.EnumerateFileSystemEntries(harness.Root.Path, "*", SearchOption.AllDirectories)];
        Assert.Contains(entries, entry => entry.EndsWith("integration.sqlite", StringComparison.Ordinal));
        if (OperatingSystem.IsWindows())
        {
            // Files take the protected, inheritable entries of the directory they are in.
            foreach (string directory in new[] { harness.Root.Path, harness.Root.IntegrationDirectory, harness.Root.CatalogDirectory })
            {
                PrivateDirectory.Require(directory);
            }

            return;
        }

        foreach (string entry in entries)
        {
            UnixFileMode mode = File.GetUnixFileMode(entry);
            Assert.True((mode & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) == 0, $"{entry} is {mode}");
        }
    }

    [Fact]
    public void ASubstitutedOrWidenedFileIsRefusedBeforeAnythingIsOpened()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // the Windows ACL checks are exercised through the hosted job; links need a privilege there
        }

        Praxis.Infrastructure.Persistence.Integration.FixtureRoot root = Praxis.Infrastructure.Persistence.Integration.FixtureRoot.Create(
            Path.Combine(workspace, "root"), TimeProvider.System);
        string marker = Path.Combine(root.Path, "fixture.json");
        string grants = Path.Combine(root.IntegrationDirectory, "integration.sqlite");
        string catalog = Path.Combine(root.CatalogDirectory, "catalog.sqlite");

        foreach (string file in new[] { marker, grants, catalog })
        {
            UnixFileMode original = File.GetUnixFileMode(file);
            File.SetUnixFileMode(file, original | UnixFileMode.GroupRead);
            Assert.Throws<UnauthorizedAccessException>(() => OpenAll(root));
            File.SetUnixFileMode(file, original);
            OpenAll(root);
        }

        // A sidecar that is widened counts as the database being widened.
        string sidecar = grants + "-wal";
        File.WriteAllBytes(sidecar, []);
        File.SetUnixFileMode(sidecar, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
        Assert.Throws<UnauthorizedAccessException>(() => OpenAll(root));
        File.Delete(sidecar);

        // A link in place of a file is not followed.
        string moved = marker + ".real";
        File.Move(marker, moved);
        File.CreateSymbolicLink(marker, moved);
        Assert.Throws<InvalidDataException>(() => Praxis.Infrastructure.Persistence.Integration.FixtureRoot.Validate(root.Path));
        File.Delete(marker);
        File.Move(moved, marker);
        Praxis.Infrastructure.Persistence.Integration.FixtureRoot.Validate(root.Path);

        // A widened subdirectory is refused too, not only the root.
        File.SetUnixFileMode(root.SourceDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead);
        Assert.Throws<UnauthorizedAccessException>(() => Praxis.Infrastructure.Persistence.Integration.FixtureRoot.Validate(root.Path));
    }

    [Fact]
    public void OwnershipIsCheckedNotOnlyPermissionBits()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string created = Path.Combine(workspace, "owned");
        PrivateDirectory.Create(created);
        PrivateDirectory.RequireCurrentUserOwns(created);

        // A directory owned by another user cannot be made here without privilege; root's own directory shows the check bites.
        Assert.Throws<UnauthorizedAccessException>(() => PrivateDirectory.RequireCurrentUserOwns("/"));
    }

    private static void OpenAll(Praxis.Infrastructure.Persistence.Integration.FixtureRoot root)
    {
        Praxis.Infrastructure.Persistence.Integration.FixtureRoot.Validate(root.Path);
        root.OpenGrants(TimeProvider.System);
        root.OpenCatalog(TimeProvider.System).Dispose();
    }

    [SupportedOSPlatform("windows")]
    private static void WidenOnWindows(string path)
    {
        DirectoryInfo directory = new(path);
        DirectorySecurity security = directory.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.Read,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        directory.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static void InheritedIsRefused(string path)
    {
        DirectoryInfo directory = new(path);
        DirectorySecurity security = directory.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: false, preserveInheritance: true);
        directory.SetAccessControl(security);
        Assert.Throws<UnauthorizedAccessException>(() => PrivateDirectory.Require(path));
    }
}
