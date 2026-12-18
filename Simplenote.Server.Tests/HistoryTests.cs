using Simplenote.Sync.History;
using Simplenote.Sync.Storage;

namespace Simplenote.Server.Tests
{
    public sealed class HistoryTests
    {
        [Fact]
        public async Task AnotherDeviceLoadsEveryEarlierVersion()
        {
            await using TestServer server = await TestServer.StartAsync();
            string token = await server.SignInAsync("a@example.com");
            await using Device phone = new(server, token);
            await using Device laptop = new(server, token);
            phone.Connect();
            laptop.Connect();

            foreach (string text in new[] { "one", "one two", "one two three", "one two three four" })
            {
                phone.SetContent("note", text);
                await Device.WaitUntilAsync(() => laptop.Content("note") == text, $"the laptop has \"{text}\"");
            }

            int current = laptop.Ghosts.Find("note")!.Version;
            Assert.Equal(4, current);

            VersionHistory history = new(new InMemoryVersionStore(), laptop.RequestVersionAsync);
            HistoryPage page = await history.LoadAsync("note", current, CancellationToken.None);
            Assert.Equal(["one two three", "one two", "one"], page.Versions.Select(version => version.Data["content"]!.GetValue<string>()));
            Assert.False(page.HasOlder);
            Assert.False(page.IsIncomplete);

            // Asking for history didn't change what the laptop has
            Assert.Equal(4, laptop.Ghosts.Find("note")!.Version);
            Assert.Equal("one two three four", laptop.Content("note"));
        }

        [Fact]
        public async Task VersionsAfterTheLatestAreUnknown()
        {
            await using TestServer server = await TestServer.StartAsync();
            await using Device phone = new(server, await server.SignInAsync("a@example.com"));
            phone.Connect();
            phone.SetContent("note", "only");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note")?.Version == 1, "the note is stored");

            Assert.Null(await phone.RequestVersionAsync("note", 2, CancellationToken.None));
            Assert.Null(await phone.RequestVersionAsync("missing", 1, CancellationToken.None));
            Assert.Equal("only", (await phone.RequestVersionAsync("note", 1, CancellationToken.None))!["content"]!.GetValue<string>());
        }

        [Fact]
        public async Task RemovedNoteKeepsItsHistory()
        {
            await using TestServer server = await TestServer.StartAsync();
            await using Device phone = new(server, await server.SignInAsync("a@example.com"));
            phone.Connect();
            phone.SetContent("note", "draft");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note")?.Version == 1, "the note is stored");
            phone.Remove("note");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note") is null, "the note is removed");

            Assert.Equal("draft", (await phone.RequestVersionAsync("note", 1, CancellationToken.None))!["content"]!.GetValue<string>());
        }

        [Fact]
        public async Task VersionAskedForOfflineArrivesAfterReconnecting()
        {
            await using TestServer server = await TestServer.StartAsync();
            await using Device phone = new(server, await server.SignInAsync("a@example.com"));
            phone.Connect();
            phone.SetContent("note", "first");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note")?.Version == 1, "the note is stored");
            phone.SetContent("note", "second");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note")?.Version == 2, "the edit is stored");

            await phone.DisconnectAsync();
            phone.Connect();
            Task<System.Text.Json.Nodes.JsonObject?> request = phone.RequestVersionAsync("note", 1, CancellationToken.None);
            Assert.Equal("first", (await request.WaitAsync(TimeSpan.FromSeconds(10)))!["content"]!.GetValue<string>());
        }
    }
}
