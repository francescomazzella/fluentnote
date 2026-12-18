using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    public sealed class CommandSearchTests
    {
        private static readonly string[] _names = ["New note", "Note history", "Print note", "Café list", "Keyboard shortcuts"];

        [Theory]
        [InlineData("", "New note|Note history|Print note|Café list|Keyboard shortcuts")]
        [InlineData("note", "Note history|New note|Print note")]
        [InlineData("cafe", "Café list")]
        [InlineData("not his", "Note history")]
        [InlineData("  PRINT ", "Print note")]
        [InlineData("history new", "")]
        public void FindsNamesWithEveryWordStartsFirst(string query, string expected)
        {
            Assert.Equal(expected, string.Join('|', CommandSearch.Filter(_names, name => name, query)));
        }
    }
}
