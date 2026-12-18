using Simplenote.Core.Merging;
using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    /// <summary>previous is the version both devices started from, local this device's, remote the other's.</summary>
    public sealed class NoteMergerTests
    {
        private static readonly DateTimeOffset _start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

        [Fact]
        public void WithoutLocalChangesTheRemoteVersionWins()
        {
            Note previous = Make("Shopping\nmilk");
            Note remote = Make("Shopping\nmilk\neggs", minutes: 5);
            Assert.Equal(remote, NoteMerger.Resolve(previous, previous, remote));
            Assert.Equal(remote, NoteMerger.Resolve(previous, local: null, remote));
        }

        [Fact]
        public void PublishingHereIsKeptWithTheLinkTheServerGave()
        {
            Note previous = Make("Recipe");
            Note local = Make("Recipe", minutes: 2) with { IsPublished = true };
            Note remote = Make("Recipe\nflour", minutes: 1) with { PublishUrl = "abc123" };

            Note merged = NoteMerger.Resolve(previous, local, remote);
            Assert.True(merged.IsPublished);
            Assert.Equal("https://app.simplenote.com/p/abc123", merged.PublicLink);
            Assert.Null((merged with { IsPublished = false }).PublicLink);
        }

        [Fact]
        public void EditsToDifferentLinesAreBothKept()
        {
            Note previous = Make("Title\nfirst\nsecond\nthird");
            Note local = Make("Title\nfirst, mine\nsecond\nthird", minutes: 2);
            Note remote = Make("Title\nfirst\nsecond\nthird, theirs", minutes: 1);
            Assert.Equal("Title\nfirst, mine\nsecond\nthird, theirs", NoteMerger.Resolve(previous, local, remote).Content);
        }

        [Fact]
        public void TheSameEditOnBothDevicesIsntDoubled()
        {
            Note previous = Make("list\n");
            Note local = Make("list\nmilk\n", minutes: 1);
            Note remote = Make("list\nmilk\n", minutes: 2);
            Assert.Equal("list\nmilk\n", NoteMerger.Resolve(previous, local, remote).Content);
        }

        [Fact]
        public void LinesAddedAtTheSamePlaceAreBothKept()
        {
            Note previous = Make("list\n");
            Note local = Make("list\nmine\n", minutes: 1);
            Note remote = Make("list\ntheirs\n", minutes: 2);
            Assert.Equal("list\ntheirs\nmine\n", NoteMerger.Resolve(previous, local, remote).Content);
        }

        [Fact]
        public void TheSameLineChangedOnBothKeepsThisDevicesEdit()
        {
            Note previous = Make("Title\nshared line\nend");
            Note local = Make("Title\nshared line, mine\nend", minutes: 1);
            Note remote = Make("Title\nshared line, theirs\nend", minutes: 2);
            Assert.Equal("Title\nshared line, mine\nend", NoteMerger.Resolve(previous, local, remote).Content);
        }

        [Fact]
        public void PinChangedRemotelyWhileEditingLocally()
        {
            Note previous = Make("text");
            Note local = Make("text, edited", minutes: 1);
            Note remote = Make("text", minutes: 2) with { IsPinned = true };
            Note result = NoteMerger.Resolve(previous, local, remote);
            Assert.Equal("text, edited", result.Content);
            Assert.True(result.IsPinned);
        }

        [Fact]
        public void TrashedOnOneDeviceAndEditedOnTheOther()
        {
            Note previous = Make("text");
            Note local = Make("text, edited", minutes: 1);
            Note remote = Make("text", minutes: 2) with { IsTrashed = true };
            Note result = NoteMerger.Resolve(previous, local, remote);
            Assert.Equal("text, edited", result.Content);
            Assert.True(result.IsTrashed);
        }

        [Fact]
        public void LocalUntrashWinsOverRemoteState()
        {
            Note previous = Make("text") with { IsTrashed = true };
            Note local = Make("text", minutes: 1);
            Note remote = Make("text, theirs", minutes: 2) with { IsTrashed = true };
            Note result = NoteMerger.Resolve(previous, local, remote);
            Assert.False(result.IsTrashed);
            Assert.Equal("text, theirs", result.Content);
        }

        [Fact]
        public void TagsAddedAndRemovedOnEachSideAreCombined()
        {
            Note previous = Make("text", tags: ["home", "old"]);
            Note local = Make("text", minutes: 1, tags: ["home", "mine"]);
            Note remote = Make("text, theirs", minutes: 2, tags: ["home", "old", "theirs"]);
            Note result = NoteMerger.Resolve(previous, local, remote);
            Assert.Equal(["home", "theirs", "mine"], result.Tags);
        }

        [Fact]
        public void TagCaseDifferencesArentDuplicates()
        {
            Note previous = Make("text");
            Note local = Make("text", minutes: 1, tags: ["Work"]);
            Note remote = Make("text, theirs", minutes: 2, tags: ["work"]);
            Assert.Equal(["work"], NoteMerger.Resolve(previous, local, remote).Tags);
        }

        [Fact]
        public void WithoutACommonVersionTheNewerEditWins()
        {
            Note local = Make("mine", minutes: 3);
            Note remote = Make("theirs", minutes: 2) with { SyncedAt = _start.AddMinutes(4) };
            Note result = NoteMerger.Resolve(previous: null, local, remote);
            Assert.Equal("mine", result.Content);
            Assert.Equal(remote.SyncedAt, result.SyncedAt);

            Assert.Equal("theirs", NoteMerger.Resolve(previous: null, Make("mine", minutes: 1), remote).Content);
        }

        [Fact]
        public void TheMergedNoteKeepsTheLatestModificationTime()
        {
            Note previous = Make("a\nb");
            Note local = Make("a, mine\nb", minutes: 7);
            Note remote = Make("a\nb, theirs", minutes: 3);
            Assert.Equal(_start.AddMinutes(7), NoteMerger.Resolve(previous, local, remote).ModifiedAt);
        }

        private static Note Make(string content, int minutes = 0, string[]? tags = null)
        {
            return new Note("note", content, _start, _start.AddMinutes(minutes), Tags: tags ?? []);
        }
    }
}
