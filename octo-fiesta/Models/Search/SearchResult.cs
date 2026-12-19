namespace octo_fiesta.Models.Search;

using octo_fiesta.Models.Domain;

/// <summary>
/// Search result combining local and external results
/// </summary>
public class SearchResult
{
    public List<Song> Songs { get; set; } = new();
    public List<Album> Albums { get; set; } = new();
    public List<Artist> Artists { get; set; } = new();
}

/// <summary>
/// One page of one kind of search results: at most <see cref="Limit"/> of them, after the first
/// <see cref="Offset"/>.
/// </summary>
public readonly record struct SearchPage(int Limit, int Offset = 0);
