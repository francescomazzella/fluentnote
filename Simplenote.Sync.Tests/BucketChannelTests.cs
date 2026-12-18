using Simplenote.Sync.Protocol;
using Simplenote.Sync.Storage;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Tests
{
    /// <summary>The client's side of the Simperium protocol, fed server messages without a socket.</summary>
    public sealed class BucketChannelTests
    {
        private readonly InMemoryGhostStore _ghosts = new();
        private readonly List<SimperiumObject> _received = [];
        private readonly List<string> _removed = [];
        private readonly List<RejectedChange> _rejected = [];
        private readonly List<string> _dropped = [];
        private readonly BucketChannel _channel;
        private bool _unauthorized;
        private bool _indexed;

        public BucketChannelTests()
        {
            _channel = new BucketChannel(0, "note", "app", "token", "client", _ghosts);
            _channel.ObjectsReceived += (_, objects) => _received.AddRange(objects);
            _channel.ObjectsRemoved += (_, ids) => _removed.AddRange(ids);
            _channel.ChangeRejected += (_, change) => _rejected.Add(change);
            _channel.LocalChangeDropped += (_, id) => _dropped.Add(id);
            _channel.Unauthorized += (_, _) => _unauthorized = true;
            _channel.IndexCompleted += (_, _) => _indexed = true;
        }

        [Fact]
        public void InitSignsInToTheBucket()
        {
            JsonObject init = Body(_channel.CreateInitMessage(), "init");
            Assert.Equal("note", init["name"]!.GetValue<string>());
            Assert.Equal("token", init["token"]!.GetValue<string>());
            Assert.Equal("app", init["app_id"]!.GetValue<string>());
        }

        [Fact]
        public void FirstSignInReadsTheIndexPageByPage()
        {
            Assert.Equal(["0:i:1:::10"], _channel.Handle("auth:me@example.com"));

            IReadOnlyList<string> next = _channel.Handle("""i:{"index":[{"id":"a","v":3,"d":{"content":"A"}}],"current":"5","mark":"a"}""");
            Assert.Equal(["0:i:1:a::10"], next);
            Assert.Null(_ghosts.ChangeVersion);

            Assert.Empty(_channel.Handle("""i:{"index":[{"id":"b","v":1,"d":{"content":"B"}}],"current":"5"}"""));
            Assert.Equal("5", _ghosts.ChangeVersion);
            Assert.True(_indexed);
            Assert.Equal(["a", "b"], _received.Select(item => item.Id));
            Assert.Equal(3, _ghosts.Find("a")!.Version);
        }

        [Fact]
        public void IndexForgetsObjectsTheServerNoLongerHas()
        {
            _ghosts.Put(new Ghost("gone", 2, new JsonObject { ["content"] = "old" }));
            _ = _channel.Handle("auth:me");
            _ = _channel.Handle("""i:{"index":[{"id":"kept","v":1,"d":{}}],"current":"9"}""");
            Assert.Null(_ghosts.Find("gone"));
            Assert.Equal(["gone"], _removed);
        }

        [Fact]
        public void LaterSignInCatchesUpFromTheChangeVersion()
        {
            _ghosts.ChangeVersion = "42";
            Assert.Equal(["0:cv:42"], _channel.Handle("auth:me"));
        }

        [Fact]
        public void UnknownChangeVersionStartsTheIndexAgain()
        {
            _ghosts.ChangeVersion = "42";
            _ = _channel.Handle("auth:me");
            Assert.Equal(["0:i:1:::10"], _channel.Handle("cv:?"));
            Assert.Null(_ghosts.ChangeVersion);
        }

        [Fact]
        public void RefusedTokenSignsOut()
        {
            Assert.Empty(_channel.Handle("""auth:{"msg":"Token invalid","code":401}"""));
            Assert.True(_unauthorized);
        }

        [Fact]
        public void ChangesWaitUntilSignedIn()
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "hello" });
            Assert.Empty(_channel.TakeOutgoing());

            JsonObject change = SingleChange(SignIn());
            Assert.Equal("n", change["id"]!.GetValue<string>());
            Assert.Equal("M", change["o"]!.GetValue<string>());
            Assert.Null(change["sv"]);
            AssertJson("""{"content":{"o":"+","v":"hello"}}""", change["v"]);
        }

        [Fact]
        public void EditOfAKnownObjectSendsADiffFromItsVersion()
        {
            _ghosts.Put(new Ghost("n", 4, new JsonObject { ["content"] = "hello" }));
            _ = SignIn();
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "hello world" });

            JsonObject change = SingleChange(_channel.TakeOutgoing());
            Assert.Equal(4, change["sv"]!.GetValue<int>());
            AssertJson("""{"content":{"o":"d","v":"=5\t+ world"}}""", change["v"]);
        }

        [Fact]
        public void UnchangedObjectSendsNothing()
        {
            _ghosts.Put(new Ghost("n", 1, new JsonObject { ["content"] = "same" }));
            _ = SignIn();
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "same" });
            Assert.Empty(_channel.TakeOutgoing());
        }

        [Fact]
        public void AcknowledgedChangeBecomesTheNewVersion()
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "hello" });
            JsonObject sent = SingleChange(SignIn());

            Assert.Empty(_channel.Handle($$$$"""c:[{"id":"n","o":"M","ev":1,"cv":"7","ccids":["{{{{Ccid(sent)}}}}"],"v":{"content":{"o":"+","v":"hello"}}}]"""));
            Assert.Equal(1, _ghosts.Find("n")!.Version);
            Assert.Equal("7", _ghosts.ChangeVersion);
            Assert.True(Assert.Single(_received).IsAcknowledgement);
        }

        [Fact]
        public void NextEditWaitsForTheAcknowledgement()
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "one" });
            JsonObject sent = SingleChange(SignIn());
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "one two" });
            Assert.Empty(_channel.TakeOutgoing());

            IReadOnlyList<string> replies = _channel.Handle($$$$"""c:[{"id":"n","o":"M","ev":1,"cv":"7","ccids":["{{{{Ccid(sent)}}}}"],"v":{"content":{"o":"+","v":"one"}}}]""");
            JsonObject next = SingleChange(replies);
            Assert.Equal(1, next["sv"]!.GetValue<int>());
        }

        [Fact]
        public void ChangeFromAnotherDeviceIsApplied()
        {
            _ghosts.Put(new Ghost("n", 1, new JsonObject { ["content"] = "hello" }));
            _ = SignIn();
            Assert.Empty(_channel.Handle("""c:[{"id":"n","o":"M","sv":1,"ev":2,"cv":"8","ccids":["other"],"v":{"content":{"o":"d","v":"=5\t+!"}}}]"""));

            Assert.Equal("hello!", _ghosts.Find("n")!.Data["content"]!.GetValue<string>());
            SimperiumObject received = Assert.Single(_received);
            Assert.False(received.IsAcknowledgement);
            Assert.Equal("hello", received.Previous!.Value.GetProperty("content").GetString());
        }

        [Fact]
        public void ChangeFromAnUnknownVersionAsksForTheWholeObject()
        {
            _ghosts.Put(new Ghost("n", 1, new JsonObject { ["content"] = "hello" }));
            _ = SignIn();
            Assert.Equal(["0:e:n.3"], _channel.Handle("""c:[{"id":"n","o":"M","sv":2,"ev":3,"cv":"8","ccids":["other"],"v":{"content":{"o":"d","v":"=5\t+!"}}}]"""));

            Assert.Empty(_channel.Handle("e:n.3\n{\"data\":{\"content\":\"hello!!\"}}"));
            Assert.Equal(3, _ghosts.Find("n")!.Version);
            Assert.Equal("hello!!", _ghosts.Find("n")!.Data["content"]!.GetValue<string>());
        }

        [Fact]
        public void RemovalFromAnotherDeviceRemovesTheObject()
        {
            _ghosts.Put(new Ghost("n", 1, []));
            _ = SignIn();
            _ = _channel.Handle("""c:[{"id":"n","o":"-","ev":2,"cv":"9","ccids":["other"]}]""");
            Assert.Null(_ghosts.Find("n"));
            Assert.Equal(["n"], _removed);
        }

        [Fact]
        public void RemovingAnObjectTheServerNeverHadSendsNothing()
        {
            _ = SignIn();
            _channel.QueueRemove("never-sent");
            Assert.Empty(_channel.TakeOutgoing());
            Assert.Equal(["never-sent"], _removed);
        }

        [Fact]
        public void RemovalTheServerDoesntKnowIsForgotten()
        {
            _ghosts.Put(new Ghost("n", 1, []));
            _ = SignIn();
            _channel.QueueRemove("n");
            JsonObject sent = SingleChange(_channel.TakeOutgoing());
            Assert.Equal("-", sent["o"]!.GetValue<string>());

            _ = _channel.Handle(Error(sent, 404));
            Assert.Null(_ghosts.Find("n"));
            Assert.Equal(["n"], _removed);
        }

        [Theory]
        [InlineData(405)]
        [InlineData(440)]
        public void WrongVersionOrBadDiffSendsTheWholeObject(int code)
        {
            _ghosts.Put(new Ghost("n", 1, new JsonObject { ["content"] = "hello" }));
            _ = SignIn();
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "hello there" });
            JsonObject sent = SingleChange(_channel.TakeOutgoing());

            JsonObject full = SingleChange(_channel.Handle(Error(sent, code)));
            Assert.Equal("""{"content":"hello there"}""", full["d"]!.ToJsonString());

            // Refused again even with everything: given up, and reported
            Assert.Empty(_channel.Handle(Error(full, code)));
            Assert.Equal(code, Assert.Single(_rejected).Code);
        }

        [Fact]
        public void ChangeOvertakenByAnotherDevicesIsHandedBackToMerge()
        {
            _ghosts.Put(new Ghost("n", 1, new JsonObject { ["content"] = "a" }));
            _ = SignIn();
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "a mine" });
            JsonObject sent = SingleChange(_channel.TakeOutgoing());

            _ = _channel.Handle("""c:[{"id":"n","o":"M","sv":1,"ev":2,"cv":"8","ccids":["other"],"v":{"content":{"o":"d","v":"=1\t+ theirs"}}}]""");
            _ = _channel.Handle(Error(sent, 405));

            Assert.Equal(["n"], _dropped);
            Assert.Empty(_rejected);
            Assert.Equal("a theirs", _ghosts.Find("n")!.Data["content"]!.GetValue<string>());
        }

        [Theory]
        [InlineData(409)]
        [InlineData(412)]
        public void DuplicateOrEmptyChangeIsQuietlyDropped(int code)
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "x" });
            JsonObject sent = SingleChange(SignIn());
            Assert.Empty(_channel.Handle(Error(sent, code)));
            Assert.Empty(_rejected);
        }

        [Theory]
        [InlineData(400)]
        [InlineData(403)]
        [InlineData(413)]
        public void RefusedChangeIsReported(int code)
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "x" });
            JsonObject sent = SingleChange(SignIn());
            _ = _channel.Handle(Error(sent, code));
            Assert.Equal(new RejectedChange("n", code), Assert.Single(_rejected));
        }

        [Fact]
        public void ReconnectingResendsChangesNotYetAcknowledged()
        {
            _ghosts.ChangeVersion = "1";
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "x" });
            JsonObject sent = SingleChange(SignIn());

            IReadOnlyList<string> again = _channel.Handle("auth:me");
            Assert.Equal("0:cv:1", again[0]);
            Assert.Equal(Ccid(sent), Ccid(Body(again[1], "c")));
        }

        [Fact]
        public async Task HistoryVersionIsAnsweredWithoutTouchingTheGhost()
        {
            _ghosts.Put(new Ghost("n", 5, new JsonObject { ["content"] = "now" }));
            _ = SignIn();
            Task<JsonObject?> request = _channel.RequestVersionAsync("n", 2, CancellationToken.None);
            Assert.Equal(["0:e:n.2"], _channel.TakeOutgoing());

            Assert.Empty(_channel.Handle("e:n.2\n{\"data\":{\"content\":\"then\"}}"));
            Assert.Equal("then", (await request)!["content"]!.GetValue<string>());
            Assert.Equal(5, _ghosts.Find("n")!.Version);
            Assert.Equal("now", _ghosts.Find("n")!.Data["content"]!.GetValue<string>());
            Assert.Empty(_received);
        }

        [Fact]
        public async Task VersionTheServerDoesntHaveIsNull()
        {
            _ = SignIn();
            Task<JsonObject?> request = _channel.RequestVersionAsync("n", 1, CancellationToken.None);
            _ = _channel.TakeOutgoing();
            _ = _channel.Handle("e:n.1\n?");
            Assert.Null(await request);
        }

        [Fact]
        public async Task VersionAskedForOfflineIsSentOnceSignedIn()
        {
            Task<JsonObject?> request = _channel.RequestVersionAsync("n", 3, CancellationToken.None);
            Assert.Empty(_channel.TakeOutgoing());

            Assert.Contains("0:e:n.3", SignIn());
            _ = _channel.Handle("e:n.3\n{\"data\":{}}");
            Assert.NotNull(await request);
        }

        [Fact]
        public void UnansweredVersionIsAskedAgainAfterReconnecting()
        {
            _ = SignIn();
            _ = _channel.RequestVersionAsync("n", 3, CancellationToken.None);
            Assert.Equal(["0:e:n.3"], _channel.TakeOutgoing());

            Assert.Contains("0:e:n.3", SignIn());
        }

        [Fact]
        public async Task CancelledRequestIsntSent()
        {
            using CancellationTokenSource cancellation = new();
            Task<JsonObject?> request = _channel.RequestVersionAsync("n", 3, cancellation.Token);
            await cancellation.CancelAsync();
            _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
            Assert.DoesNotContain("0:e:n.3", SignIn());
        }

        [Fact]
        public async Task SameVersionAskedTwiceIsSentOnce()
        {
            _ = SignIn();
            Task<JsonObject?> first = _channel.RequestVersionAsync("n", 2, CancellationToken.None);
            Task<JsonObject?> second = _channel.RequestVersionAsync("n", 2, CancellationToken.None);
            Assert.Equal(["0:e:n.2"], _channel.TakeOutgoing());
            _ = _channel.Handle("e:n.2\n{\"data\":{\"content\":\"x\"}}");
            Assert.NotNull(await first);
            Assert.NotNull(await second);
        }

        [Fact]
        public void UnaskedVersionIsIgnored()
        {
            _ghosts.Put(new Ghost("n", 5, new JsonObject { ["content"] = "now" }));
            _ = SignIn();
            _ = _channel.Handle("e:n.2\n{\"data\":{\"content\":\"stale\"}}");
            Assert.Equal(5, _ghosts.Find("n")!.Version);
        }

        [Fact]
        public void ChangeCountsAsUnsentUntilAcknowledged()
        {
            int raised = 0;
            _channel.StateChanged += (_, _) => raised++;
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "x" });
            Assert.Equal(1, _channel.UnsentCount);

            JsonObject sent = SingleChange(SignIn());
            Assert.Equal(1, _channel.UnsentCount);

            _ = _channel.Handle($$$$"""c:[{"id":"n","o":"M","ev":1,"cv":"7","ccids":["{{{{Ccid(sent)}}}}"],"v":{"content":{"o":"+","v":"x"}}}]""");
            Assert.Equal(0, _channel.UnsentCount);
            Assert.Equal(2, raised);
        }

        [Fact]
        public void UnchangedObjectIsntUnsent()
        {
            _ghosts.Put(new Ghost("n", 1, new JsonObject { ["content"] = "same" }));
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "same" });
            Assert.Equal(0, _channel.UnsentCount);
        }

        [Fact]
        public void ChangesMadeOfflineStayUnsent()
        {
            _ghosts.Put(new Ghost("a", 1, new JsonObject { ["content"] = "a" }));
            _channel.QueueModify("a", _ => new JsonObject { ["content"] = "a, edited" });
            _channel.QueueModify("b", _ => new JsonObject { ["content"] = "new" });
            _channel.QueueRemove("a");
            Assert.Equal(2, _channel.UnsentCount);
            Assert.Empty(_channel.TakeOutgoing());
            Assert.Equal(2, _channel.UnsentCount);
        }

        [Fact]
        public void EditWhileSendingStaysUnsentAfterTheFirstAcknowledgement()
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "one" });
            JsonObject sent = SingleChange(SignIn());
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "one two" });

            _ = _channel.Handle($$$$"""c:[{"id":"n","o":"M","ev":1,"cv":"7","ccids":["{{{{Ccid(sent)}}}}"],"v":{"content":{"o":"+","v":"one"}}}]""");
            Assert.Equal(1, _channel.UnsentCount);
        }

        [Theory]
        [InlineData(409)]
        [InlineData(413)]
        public void RefusedOrDuplicateChangeIsNoLongerUnsent(int code)
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "x" });
            JsonObject sent = SingleChange(SignIn());
            _ = _channel.Handle(Error(sent, code));
            Assert.Equal(0, _channel.UnsentCount);
        }

        [Fact]
        public void RemovingWhatTheServerNeverHadIsntUnsent()
        {
            _channel.QueueModify("n", _ => new JsonObject { ["content"] = "draft" });
            _channel.QueueRemove("n");
            Assert.Equal(0, _channel.UnsentCount);
        }

        [Fact]
        public void DownloadingWhileReadingTheIndex()
        {
            Assert.False(_channel.IsDownloading);
            _ = _channel.Handle("auth:me");
            Assert.True(_channel.IsDownloading);
            _ = _channel.Handle("""i:{"index":[],"current":"1"}""");
            Assert.False(_channel.IsDownloading);
        }

        private static void AssertJson(string expected, JsonNode? actual)
        {
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"Got {actual?.ToJsonString()}");
        }

        private static JsonObject Body(string message, string command)
        {
            string prefix = $"0:{command}:";
            Assert.StartsWith(prefix, message, StringComparison.Ordinal);
            return (JsonObject)JsonNode.Parse(message[prefix.Length..])!;
        }

        private static JsonObject SingleChange(IReadOnlyList<string> messages)
        {
            return Body(Assert.Single(messages, message => message.StartsWith("0:c:", StringComparison.Ordinal)), "c");
        }

        private static string Ccid(JsonObject change)
        {
            return change["ccid"]!.GetValue<string>();
        }

        private static string Error(JsonObject sent, int code)
        {
            return $$"""c:[{"id":"{{sent["id"]!.GetValue<string>()}}","ccids":["{{Ccid(sent)}}"],"error":{{code}}}]""";
        }

        /// <summary>Signs in as a device that has synced before, so changes go out right away; returns what it sends.</summary>
        private IReadOnlyList<string> SignIn()
        {
            _ghosts.ChangeVersion ??= "1";
            return _channel.Handle("auth:me");
        }
    }
}
