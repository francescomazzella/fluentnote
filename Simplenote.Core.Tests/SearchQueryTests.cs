using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    public sealed class SearchQueryTests
    {
        private static readonly string[] _tags = ["shopping", "Shared", "work", "home"];

        private static readonly Note _groceries = Make("Groceries: milk, bread and chocolate\nCall Stefano", "home");

        [Fact]
        public void ParsesWordsPhrasesAndTags()
        {
            SearchQuery query = SearchQuery.Parse("milk tag:Shopping \"two words\" tag:");
            Assert.Equal(["milk", "two words"], query.Terms);
            Assert.Equal(["Shopping"], query.Tags);
        }

        [Theory]
        [InlineData("milk tag:Shopping \"two words\"", true)]
        [InlineData("tag:work", false)]
        [InlineData("milk bread", false)]
        [InlineData("MILK", true)]
        [InlineData("\"words here\"", true)]
        [InlineData("\"here words\"", false)]
        [InlineData("", true)]
        public void NoteMustHaveEveryWordAndTag(string text, bool matches)
        {
            Note note = Make("Buy MILK\nand two words here", "shopping", "home");
            Assert.Equal(matches, SearchQuery.Parse(text).Matches(note));
        }

        [Fact]
        public void AccentsAreIgnored()
        {
            Assert.True(SearchQuery.Parse("cafe").Matches(Make("Il Café è aperto")));
            Assert.True(SearchQuery.Parse("café").Matches(Make("cafe")));
        }

        [Theory]
        [InlineData("an and", "Banana and", "1+4 7+3")]
        [InlineData("cafe e", "Il Café è", "3+4 8+1")]
        [InlineData("xyz", "nothing", "")]
        public void FindMatchesGivesMergedRanges(string query, string text, string expected)
        {
            IEnumerable<string> ranges = SearchQuery.Parse(query).FindMatches(text).Select(match => $"{match.Start}+{match.Length}");
            Assert.Equal(expected, string.Join(" ", ranges));
        }

        [Theory]
        [InlineData("milk tag:sh", "tag:shopping|tag:Shared")]
        [InlineData("wo", "tag:work")]
        [InlineData("tag:", "tag:shopping|tag:Shared|tag:work|tag:home")]
        [InlineData("work ", "")]
        [InlineData("tag:shopping tag:sh", "tag:Shared")]
        public void SuggestsTagsForTheWordBeingTyped(string text, string expected)
        {
            Assert.Equal(expected, string.Join("|", SearchQuery.SuggestTags(text, _tags)));
        }

        [Theory]
        [InlineData("milk tag:sh", "tag:shopping", "milk tag:shopping ")]
        [InlineData("wo", "tag:work", "tag:work ")]
        public void SuggestionReplacesTheWordBeingTyped(string text, string suggestion, string expected)
        {
            Assert.Equal(expected, SearchQuery.ApplySuggestion(text, suggestion));
        }

        // Null: no near matches
        [Theory]
        [InlineData("brean", "bread")]
        [InlineData("chcoolate", "chocolate")]
        [InlineData("chocolatte grocerys", "chocolate|Groceries")]
        [InlineData("milk brea", "milk|brea")]
        [InlineData("butter", null)]
        [InlineData("mlk", null)]
        [InlineData("tag:work brean", null)]
        [InlineData("tag:home brean", "bread")]
        [InlineData("stéfano", "stéfano")]
        [InlineData("\"brean and\"", null)]
        public void NearMatchesAllowAFewTypos(string query, string? expected)
        {
            IReadOnlyList<string>? words = SearchQuery.Parse(query).FindNearMatches(_groceries);
            Assert.Equal(expected, words is null ? null : string.Join("|", words));
        }

        private static Note Make(string content, params string[] tags)
        {
            return new Note(Guid.NewGuid().ToString(), content, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, Tags: tags);
        }
    }
}
