using octo_fiesta.Models.Domain;
using octo_fiesta.Services.Common;
using Xunit;

namespace octo_fiesta.Tests;

// fork: guards against an empty FolderTemplate (FOLDER_TEMPLATE unset in
// compose) collapsing every download onto Unknown.flac and overwriting it.
public class PathHelperEmptyTemplateTests
{
    private static readonly string Sep = Path.DirectorySeparatorChar.ToString();
    private const string DefaultTemplate = "{artist}/{album}/{track} - {title}";

    private static Song TestSong() => new()
    {
        Title = "Everything in Its Right Place",
        Artist = "Radiohead",
        Album = "Kid A",
        Track = 1
    };

    [Fact]
    public void BuildTrackPath_EmptyTemplate_FallsBackToDefault()
    {
        var result = PathHelper.BuildTrackPath("/downloads", TestSong(), ".flac", "", "FLAC");

        Assert.Equal($"/downloads{Sep}Radiohead{Sep}Kid A{Sep}01 - Everything in Its Right Place.flac", result);
    }

    [Fact]
    public void BuildTrackPath_WhitespaceTemplate_FallsBackToDefault()
    {
        var result = PathHelper.BuildTrackPath("/downloads", TestSong(), ".flac", "   ", "FLAC");

        Assert.Equal($"/downloads{Sep}Radiohead{Sep}Kid A{Sep}01 - Everything in Its Right Place.flac", result);
    }

    [Fact]
    public void BuildTrackPath_NullTemplate_FallsBackToDefault()
    {
        var result = PathHelper.BuildTrackPath("/downloads", TestSong(), ".flac", null!, "FLAC");

        Assert.Equal($"/downloads{Sep}Radiohead{Sep}Kid A{Sep}01 - Everything in Its Right Place.flac", result);
    }

    [Fact]
    public void BuildTrackPath_EmptyTemplate_MatchesExplicitDefaultTemplate()
    {
        var fromEmpty = PathHelper.BuildTrackPath("/downloads", TestSong(), ".flac", "", "FLAC");
        var fromDefault = PathHelper.BuildTrackPath("/downloads", TestSong(), ".flac", DefaultTemplate, "FLAC");

        Assert.Equal(fromDefault, fromEmpty);
    }
}
