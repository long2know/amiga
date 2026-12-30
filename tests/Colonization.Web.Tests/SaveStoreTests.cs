using Colonization.Web.Sessions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colonization.Web.Tests;

public sealed class SaveStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "test-saves", Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private const string Id = "client-0123456789abcdef";

    private SaveStore Store(TimeSpan? retention = null) =>
        new(new WebHostSettings { SaveDirectory = _root, MaxSaveFileBytes = 100, SaveRetention = retention ?? TimeSpan.FromDays(30) },
            NullLogger<SaveStore>.Instance, _time);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData("COLONY03.SAV", "Colony03.sav")]
    [InlineData("colony09.sav", "Colony09.sav")]
    [InlineData("hallfame.DAT", "HallFame.dat")]
    [InlineData("Colony3.sav", null)]
    [InlineData("../Colony03.sav", null)]
    [InlineData("Colony03.sav.exe", null)]
    public void CanonicalNamesFollowTheGame(string name, string? expected) => Assert.Equal(expected, SaveStore.CanonicalFileName(name));

    [Fact]
    public void ClientFolderIsStablePrivateAndPerClient()
    {
        var store = Store();
        string dir = store.ClientDirectory(Id);
        Assert.Equal(dir, Store().ClientDirectory(Id));
        Assert.NotEqual(dir, store.ClientDirectory("another-client-0123456789"));
        Assert.DoesNotContain(Id, dir);
        Assert.StartsWith(_root, dir);
        Assert.Throws<ArgumentException>(() => store.ClientDirectory("../../etc"));
    }

    [Fact]
    public void WriteReadListDelete()
    {
        var store = Store();
        Assert.Equal("Colony02.sav", store.Write(Id, "COLONY02.SAV", [9, 8]));
        Assert.Equal([9, 8], store.Read(Id, "colony02.sav"));
        File.WriteAllBytes(Path.Combine(store.ClientDirectory(Id), "notes.txt"), [1]);
        Assert.Equal("Colony02.sav", Assert.Single(store.List(Id)).Name);
        Assert.Throws<ArgumentException>(() => store.Write(Id, "Colony01.sav", new byte[101]));
        Assert.Throws<ArgumentException>(() => store.Write(Id, "x.sav", [1]));
        Assert.True(store.Delete(Id, "Colony02.sav"));
        Assert.Null(store.Read(Id, "Colony02.sav"));
    }

    [Fact]
    public void PruneRemovesOnlyExpiredInactiveFolders()
    {
        var store = Store(TimeSpan.FromDays(30));
        _time.Advance(TimeSpan.FromDays(30_000)); // ~2052: well past the files' real timestamps
        string idle = store.ClientDirectory(Id), active = store.ClientDirectory("active-client-0123456789");
        store.Write(Id, "Colony00.sav", [1]);
        Assert.Equal(1, store.Prune([active]));
        Assert.False(Directory.Exists(idle));
        Assert.True(Directory.Exists(active));
    }

    [Fact]
    public async Task ManagerUsesThePersistentFolderAndEndsSessionsForRestart()
    {
        var store = Store();
        var factory = new FakeGameFactory();
        await using var m = new SessionManager(factory, new WebHostSettings(), NullLoggerFactory.Instance, _time, store);
        var withId = m.Acquire(null, start: false, clientId: Id).Session!;
        var without = m.Acquire(null, start: false).Session!;
        Assert.Equal(store.ClientDirectory(Id), withId.SaveDirectory);
        Assert.Equal([store.ClientDirectory(Id), null], factory.SaveDirectories);
        Assert.Null(without.SaveDirectory);

        m.Shutdown();
        Assert.Equal("restart", withId.EndReason);
        Assert.Equal("restart", without.EndReason);
    }
}
