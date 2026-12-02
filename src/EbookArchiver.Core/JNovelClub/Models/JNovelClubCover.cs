namespace EbookArchiver.JNovelClub.Models
{
    internal sealed class JNovelClubCover
    {
        //[JsonPropertyName("originalUrl")]
        public string? OriginalUrl { get; set; }
        //[JsonPropertyName("coverUrl")]
        public string? CoverUrl { get; set; }
        //[JsonPropertyName("thumbnailUrl")]
        public string? ThumbnailUrl { get; set; }
    }
}
