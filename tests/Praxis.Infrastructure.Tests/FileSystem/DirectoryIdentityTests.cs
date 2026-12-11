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
}
