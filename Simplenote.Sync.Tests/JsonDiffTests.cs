using Simplenote.Sync.Diff;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Tests
{
    public sealed class JsonDiffTests
    {
        // Made by node-simperium's jsondiff, the code the other Simplenote apps sync with (see Fixtures/README.md)
        private static readonly JsonObject[] _reference = [.. ((JsonArray)JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "jsondiff-reference.json")))!).OfType<JsonObject>()];

        public static TheoryData<string> ReferenceCases()
        {
            TheoryData<string> names = [];
            foreach (JsonObject item in _reference)
            {
                names.Add(item["name"]!.GetValue<string>());
            }

            return names;
        }

        [Theory]
        [MemberData(nameof(ReferenceCases))]
        public void AppliesDiffsMadeByTheOtherApps(string name)
        {
            JsonObject item = _reference.Single(entry => entry["name"]!.GetValue<string>() == name);
            JsonObject patched = JsonDiff.ApplyObjectDiff((JsonObject)item["from"]!, (JsonObject)item["diff"]!);
            Assert.True(JsonNode.DeepEquals(item["to"], patched), $"Got {patched.ToJsonString()}");
        }

        [Theory]
        [MemberData(nameof(ReferenceCases))]
        public void OwnDiffsTurnOneVersionIntoTheOther(string name)
        {
            JsonObject item = _reference.Single(entry => entry["name"]!.GetValue<string>() == name);
            JsonObject from = (JsonObject)item["from"]!;
            JsonObject to = (JsonObject)item["to"]!;
            Assert.True(JsonNode.DeepEquals(to, JsonDiff.ApplyObjectDiff(from, JsonDiff.CreateObjectDiff(from, to))));
        }

        [Theory]
        [InlineData("hello world", "hello there world", "=6\t+there \t=5")]
        [InlineData("abc", "", "-3")]
        [InlineData("", "new", "+new")]
        [InlineData("same", "same", "=4")]
        [InlineData("a b", "a  b", "=2\t+ \t=1")]
        [InlineData("x", "x é", "=1\t+ %C3%A9")]
        [InlineData("x", "x %", "=1\t+ %25")]
        [InlineData("x", "x/y?z#w", "=1\t+/y?z#w")]
        public void TextDeltaUsesTheDiffMatchPatchFormat(string from, string to, string delta)
        {
            Assert.Equal(delta, JsonDiff.CreateTextDelta(from, to));
            Assert.Equal(to, JsonDiff.ApplyTextDelta(from, delta));
        }

        [Theory]
        [InlineData("a😀b", "a😃b")]
        [InlineData("😀", "😀😀")]
        [InlineData("😀x", "x")]
        [InlineData("x😀", "x")]
        [InlineData("👍🏽 ok", "👍🏿 ok")]
        public void TextDeltaNeverSplitsAnEmoji(string from, string to)
        {
            string delta = JsonDiff.CreateTextDelta(from, to);
            Assert.DoesNotContain("%EF%BF%BD", delta, StringComparison.Ordinal);
            Assert.Equal(to, JsonDiff.ApplyTextDelta(from, delta));
        }

        [Theory]
        [InlineData("abc", "=4")]
        [InlineData("abc", "=2")]
        [InlineData("abc", "-1\t=5")]
        [InlineData("abc", "?3")]
        public void DeltaThatDoesntFitTheTextIsRefused(string text, string delta)
        {
            _ = Assert.Throws<FormatException>(() => JsonDiff.ApplyTextDelta(text, delta));
        }

        [Fact]
        public void UnknownOperationIsRefused()
        {
            JsonObject diff = new() { ["content"] = new JsonObject { ["o"] = "?", ["v"] = "x" } };
            _ = Assert.Throws<FormatException>(() => JsonDiff.ApplyObjectDiff(new JsonObject { ["content"] = "a" }, diff));
        }

        [Fact]
        public void ListAdditionsPastTheTenthItemKeepTheirOrder()
        {
            JsonArray tags = [.. Enumerable.Range(0, 9).Select(i => (JsonNode)$"t{i}")];
            JsonObject diff = [];
            for (int i = 9; i < 13; i++)
            {
                diff[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonObject { ["o"] = "+", ["v"] = $"t{i}" };
            }

            JsonArray patched = JsonDiff.ApplyListDiff(tags, diff);
            Assert.Equal(Enumerable.Range(0, 13).Select(i => $"t{i}"), patched.Select(tag => tag!.GetValue<string>()));
        }

        [Fact]
        public void NumbersCanBeIncremented()
        {
            JsonObject diff = new() { ["count"] = new JsonObject { ["o"] = "I", ["v"] = 3 } };
            Assert.Equal(5, JsonDiff.ApplyObjectDiff(new JsonObject { ["count"] = 2 }, diff)["count"]!.GetValue<long>());

            JsonObject parsed = (JsonObject)JsonNode.Parse("""{"count":2.5}""")!;
            Assert.Equal("4", JsonDiff.ApplyObjectDiff(parsed, (JsonObject)JsonNode.Parse("""{"count":{"o":"I","v":1.5}}""")!)["count"]!.ToJsonString());
        }

        [Fact]
        public void DiffingDoesntChangeTheSource()
        {
            JsonObject from = new() { ["content"] = "a", ["tags"] = new JsonArray("x") };
            string before = from.ToJsonString();
            _ = JsonDiff.ApplyObjectDiff(from, JsonDiff.CreateObjectDiff(from, new JsonObject { ["content"] = "b", ["tags"] = new JsonArray("y") }));
            Assert.Equal(before, from.ToJsonString());
        }
    }

    public sealed class TextMergeTests
    {
        [Theory]
        [InlineData("a\nb\nc", "A\nb\nc", "a\nb\nC", "A\nb\nC")]
        [InlineData("a\nb", "a\nb", "a\nB", "a\nB")]
        [InlineData("a\nb", "a\nB", "a\nb", "a\nB")]
        [InlineData("a\nb", "a\nX", "a\nY", "a\nX")]
        [InlineData("a\n", "a\nmine\n", "a\ntheirs\n", "a\ntheirs\nmine\n")]
        [InlineData("a\n", "a\nsame\n", "a\nsame\n", "a\nsame\n")]
        [InlineData("a\nb\nc\nd", "a\nc\nd", "a\nb\nc\nD", "a\nc\nD")]
        [InlineData("a\nb", "a\nB", "a\nb\nc", "a\nB\nc")]
        [InlineData("a\nb", "a\nb\nmine", "a\nb\ntheirs", "a\nb\ntheirs\nmine")]
        [InlineData("a\nb\n", "A\nb\n", "a\nb\nc\n", "A\nb\nc\n")]
        [InlineData("", "mine", "theirs", "mine")]
        public void KeepsBothSidesChangesWhereTheyDontOverlap(string original, string mine, string theirs, string expected)
        {
            Assert.Equal(expected, TextMerge.Merge(original, mine, theirs));
        }

        [Fact]
        public void LongNotesMergeQuickly()
        {
            string original = string.Concat(Enumerable.Range(0, 5000).Select(i => $"line {i}\n"));
            string mine = original.Replace("line 10\n", "line ten\n", StringComparison.Ordinal);
            string theirs = original.Replace("line 4990\n", "line 4990, theirs\n", StringComparison.Ordinal);
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            string merged = TextMerge.Merge(original, mine, theirs);
            Assert.Contains("line ten\n", merged, StringComparison.Ordinal);
            Assert.Contains("line 4990, theirs\n", merged, StringComparison.Ordinal);
            Assert.True(watch.ElapsedMilliseconds < 2000, $"Took {watch.ElapsedMilliseconds} ms");
        }
    }
}
