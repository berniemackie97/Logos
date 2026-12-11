using Praxis.Infrastructure.FileSystem;
using Praxis.Infrastructure.Tests.Support;
using Xunit;

namespace Praxis.Infrastructure.Tests.FileSystem;

public sealed class DirectoryIdentityTests : IDisposable
{
    private readonly string workspace = Path.Combine(TestPaths.Temp, "praxis-identity-" + Guid.NewGuid().ToString("N"));

    public DirectoryIdentityTests() => Directory.CreateDirectory(workspace);

    public void Dispose() => Directory.Delete(workspace, recursive: true);

    [Fact]
    public async Task ChangingAFoldersContentsDoesNotChangeItsIdentity()
    {
        string folder = Directory.CreateDirectory(Path.Combine(workspace, "inbox")).FullName;
        string identity = DirectoryIdentity.Read(folder);

        await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "x");
        await Task.Delay(1100);
        Directory.CreateDirectory(Path.Combine(folder, "nested"));
        File.Delete(Path.Combine(folder, "a.txt"));

        Assert.Equal(identity, DirectoryIdentity.Read(folder));
        Assert.Equal(identity, DirectoryIdentity.TryRead(folder));
    }

    [Fact]
    public void DifferentFoldersHaveDifferentIdentities()
    {
        string one = Directory.CreateDirectory(Path.Combine(workspace, "one")).FullName;
        string two = Directory.CreateDirectory(Path.Combine(workspace, "two")).FullName;

        Assert.NotEqual(DirectoryIdentity.Read(one), DirectoryIdentity.Read(two));
    }

    [Fact]
    public void AFolderDeletedAndRecreatedAtTheSamePathIsAnotherFolder()
    {
        string folder = Path.Combine(workspace, "inbox");
        Directory.CreateDirectory(folder);
        HashSet<string> seen = [DirectoryIdentity.Read(folder)];

        // File systems reuse inode numbers quickly, so a replaced folder must still look different.
        for (int attempt = 0; attempt < 25; attempt++)
        {
            Directory.Delete(folder);
            Directory.CreateDirectory(folder);
            Assert.True(seen.Add(DirectoryIdentity.Read(folder)), "a recreated folder repeated an earlier identity");
        }
    }

    [Fact]
    public void AMissingFolderHasNoIdentity()
    {
        string missing = Path.Combine(workspace, "missing");

        Assert.Null(DirectoryIdentity.TryRead(missing));
        Assert.Throws<DirectoryNotFoundException>(() => DirectoryIdentity.Read(missing));
    }

    [Fact]
    public void ALinkHasItsOwnIdentityNotItsTargets()
    {
        string target = Directory.CreateDirectory(Path.Combine(workspace, "target")).FullName;
        string link = Path.Combine(workspace, "link");
        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (OperatingSystem.IsWindows() && exception is IOException or UnauthorizedAccessException)
        {
            // Creating links needs a privilege on Windows that an ordinary developer account may lack.
            return;
        }

        Assert.NotEqual(DirectoryIdentity.Read(target), DirectoryIdentity.Read(link));
    }

    [Fact]
    public void AFileSystemWithoutABirthTimeYieldsNoIdentityAtAll()
    {
        byte[] withoutBirthTime = new byte[512];
        withoutBirthTime[0] = 0xff;
        byte[] withBirthTime = new byte[512];
        BitConverter.GetBytes(0x8ffu).CopyTo(withBirthTime, 0);
        BitConverter.GetBytes(4729956ul).CopyTo(withBirthTime, 32);
        BitConverter.GetBytes(1_700_000_000L).CopyTo(withBirthTime, 80);

        Assert.Throws<IOException>(() => DirectoryIdentity.FromStatx(withoutBirthTime));
        Assert.Contains("4729956", DirectoryIdentity.FromStatx(withBirthTime), StringComparison.Ordinal);
        Assert.EndsWith("1700000000.0", DirectoryIdentity.FromStatx(withBirthTime), StringComparison.Ordinal);
    }
}

