namespace EbookArchiver.KindleLibraryGatherer
{
    internal sealed class LibraryResult
    {
        public LibraryItem[] ItemsList { get; set; } = Array.Empty<LibraryItem>();

        public string? PaginationToken { get; set; }
    }
}
