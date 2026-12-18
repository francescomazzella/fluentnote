using Simplenote.Sync.Auth;

namespace Simplenote.Server.Tests
{
    /// <summary>The server and the app's sync client together, over a real WebSocket.</summary>
    public sealed class SyncTests
    {
        [Fact]
        public async Task NoteMadeOnOneDeviceReachesTheOther()
        {
            await using TestServer server = await TestServer.StartAsync();
            string token = await server.SignInAsync("a@example.com");
            await using Device phone = new(server, token);
            await using Device laptop = new(server, token);
            phone.Connect();
            laptop.Connect();
            await Device.WaitUntilAsync(() => phone.HasIndexed && laptop.HasIndexed, "both devices have read the (empty) index");

            phone.SetContent("note1", "Groceries\nmilk");
            await Device.WaitUntilAsync(() => laptop.Content("note1") == "Groceries\nmilk", "the laptop has the new note");

            laptop.SetContent("note1", "Groceries\nmilk\neggs");
            await Device.WaitUntilAsync(() => phone.Content("note1") == "Groceries\nmilk\neggs", "the phone has the edit");
            Assert.Equal(2, phone.Ghosts.Find("note1")!.Version);
            Assert.Equal(2, laptop.Ghosts.Find("note1")!.Version);
        }

        [Fact]
        public async Task NewDeviceReadsEveryNoteFromTheIndex()
        {
            await using TestServer server = await TestServer.StartAsync();
            string token = await server.SignInAsync("a@example.com");
            await using Device phone = new(server, token);
            phone.Connect();
            await Device.WaitUntilAsync(() => phone.HasIndexed, "the phone has read the index");

            // More than one index page (the client asks for 10 at a time)
            for (int i = 0; i < 25; i++)
            {
                phone.SetContent($"note{i:D2}", $"Note {i}");
            }

            await Device.WaitUntilAsync(() => Enumerable.Range(0, 25).All(i => phone.Ghosts.Find($"note{i:D2}")?.Version == 1), "every note is acknowledged");
            await Device.WaitUntilAsync(() => phone.UnsentCount == 0, "nothing is left unsent");

            await using Device laptop = new(server, token);
            laptop.Connect();
            await Device.WaitUntilAsync(() => laptop.HasIndexed, "the laptop has read the index");
            Assert.Equal(25, laptop.Ghosts.Ids.Count);
            Assert.Equal("Note 24", laptop.Content("note24"));
        }

        [Fact]
        public async Task DeviceCatchesUpAfterBeingOffline()
        {
            await using TestServer server = await TestServer.StartAsync();
            string token = await server.SignInAsync("a@example.com");
            await using Device phone = new(server, token);
            await using Device laptop = new(server, token);
            phone.Connect();
            laptop.Connect();
            phone.SetContent("note1", "one");
            await Device.WaitUntilAsync(() => laptop.Content("note1") == "one", "the laptop has the note");

            await laptop.DisconnectAsync();
            phone.SetContent("note1", "one two");
            phone.SetContent("note2", "another");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note2")?.Version == 1, "the phone's changes are acknowledged");

            // Reconnects from its change version, like the app after a restart
            laptop.Connect();
            await Device.WaitUntilAsync(() => laptop.Content("note1") == "one two" && laptop.Content("note2") == "another", "the laptop has caught up");
        }

        [Fact]
        public async Task RemovedNoteIsRemovedEverywhere()
        {
            await using TestServer server = await TestServer.StartAsync();
            string token = await server.SignInAsync("a@example.com");
            await using Device phone = new(server, token);
            await using Device laptop = new(server, token);
            phone.Connect();
            laptop.Connect();
            phone.SetContent("note1", "temporary");
            await Device.WaitUntilAsync(() => laptop.Content("note1") == "temporary", "the laptop has the note");

            laptop.Remove("note1");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note1") is null, "the phone removed the note");
        }

        [Fact]
        public async Task EditsMadeOfflineOnBothDevicesBothSurvive()
        {
            await using TestServer server = await TestServer.StartAsync();
            string token = await server.SignInAsync("a@example.com");
            await using Device phone = new(server, token);
            await using Device laptop = new(server, token);
            phone.Connect();
            laptop.Connect();
            phone.SetContent("note1", "start");
            await Device.WaitUntilAsync(() => laptop.Content("note1") == "start", "the laptop has the note");

            await laptop.DisconnectAsync();
            phone.SetContent("note1", "start, phone");
            await Device.WaitUntilAsync(() => phone.Ghosts.Find("note1")?.Version == 2, "the phone's edit is acknowledged");

            // The laptop's offline edit was made from version 1: the server refuses it, and the client asks the
            // app to merge and send it again, as the app does with its three-way merge
            laptop.SetContent("note1", "start, laptop");
            laptop.Connect();
            await Device.WaitUntilAsync(() => laptop.Dropped().Contains("note1"), "the laptop is told its edit was superseded");
            Assert.Equal("start, phone", laptop.Content("note1"));

            laptop.SetContent("note1", "start, phone, laptop");
            await Device.WaitUntilAsync(() => phone.Content("note1") == "start, phone, laptop", "the phone has the merged note");
            Assert.Equal(3, laptop.Ghosts.Find("note1")!.Version);
        }

        [Fact]
        public async Task TooLargeNoteIsRefusedWith413()
        {
            await using TestServer server = await TestServer.StartAsync(options => options.MaxObjectBytes = 2000);
            string token = await server.SignInAsync("a@example.com");
            await using Device phone = new(server, token);
            phone.Connect();

            phone.SetContent("big", new string('x', 5000));
            await Device.WaitUntilAsync(() => phone.Rejected().Count > 0, "the change is refused");
            Assert.Equal(413, phone.Rejected()[0].Code);
            Assert.Null(phone.Ghosts.Find("big"));
        }

        [Fact]
        public async Task AccountsDontSeeEachOthersNotes()
        {
            await using TestServer server = await TestServer.StartAsync();
            await using Device alice = new(server, await server.SignInAsync("alice@example.com"));
            alice.Connect();
            alice.SetContent("secret", "alice's");
            await Device.WaitUntilAsync(() => alice.Ghosts.Find("secret")?.Version == 1, "alice's note is stored");

            await using Device bob = new(server, await server.SignInAsync("bob@example.com"));
            bob.Connect();
            await Device.WaitUntilAsync(() => bob.HasIndexed, "bob has read his index");
            Assert.Empty(bob.Ghosts.Ids);
        }

        [Fact]
        public async Task WrongPasswordIsAnInvalidLogin()
        {
            await using TestServer server = await TestServer.StartAsync();
            _ = await server.SignInAsync("a@example.com");

            SimperiumAuthException error = await Assert.ThrowsAsync<SimperiumAuthException>(
                () => server.Auth().AuthorizeAsync("a@example.com", "wrong password", server.Address));
            Assert.Equal(AuthFailure.InvalidCredentials, error.Reason);

            error = await Assert.ThrowsAsync<SimperiumAuthException>(
                () => server.Auth().AuthorizeAsync("nobody@example.com", TestServer.Password, server.Address));
            Assert.Equal(AuthFailure.InvalidCredentials, error.Reason);
        }

        [Fact]
        public async Task WrongApiKeyIsRefused()
        {
            await using TestServer server = await TestServer.StartAsync();
            _ = await server.SignInAsync("a@example.com");

            SimperiumServer wrongKey = server.Address with { ApiKey = "not the key" };
            SimperiumAuthException error = await Assert.ThrowsAsync<SimperiumAuthException>(
                () => server.Auth().AuthorizeAsync("a@example.com", TestServer.Password, wrongKey));
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, error.StatusCode);
        }

        [Fact]
        public async Task TooManySignInsAreLimited()
        {
            await using TestServer server = await TestServer.StartAsync(options => options.SignInAttemptsPerMinute = 3);
            _ = await server.SignInAsync("a@example.com");

            for (int i = 0; i < 2; i++)
            {
                _ = await server.Auth().AuthorizeAsync("a@example.com", TestServer.Password, server.Address);
            }

            SimperiumAuthException error = await Assert.ThrowsAsync<SimperiumAuthException>(
                () => server.Auth().AuthorizeAsync("a@example.com", TestServer.Password, server.Address));
            Assert.Equal(AuthFailure.TooManyRequests, error.Reason);
        }
    }
}
