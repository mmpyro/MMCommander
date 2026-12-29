using System.Text.RegularExpressions;

namespace IOLib
{
    public class SearchParameters
    {
        public string StartDirectoryPath { get; set; }
        public string SearchPhrase { get; set; }
        public bool Recursive { get; set; }
        public MatchOptions MatchOptions { get; set; }
        public RegexOptions RegexOptions { get; set; }
        // Plain text to find inside files; null or empty searches by name only.
        public string Text { get; set; }
        public bool TextMatchCase { get; set; }

        public SearchParameters(string startDirectoryPath, string searchFrase, bool recursive = false)
        {
            StartDirectoryPath = startDirectoryPath;
            SearchPhrase = searchFrase;
            Recursive = recursive;
        }
    }
}