namespace Lapillos.Tests;

public class MediaHostsTests
{
    [Fact]
    public void Wikipedia_serves_media_from_wikimedias_image_hosts_only() =>
        Assert.Equal(["upload.wikimedia.org", "thumb.wikimedia.org"], MediaHosts.Of(WikipediaSource.Id));

    [Fact]
    public void Zotero_serves_no_media() => Assert.Empty(MediaHosts.Of(ZoteroSource.Id));

    [Fact]
    public void Every_source_says_which_hosts_it_serves_media_from()
    {
        foreach (var source in SourceCatalog.All)
        {
            Assert.NotNull(MediaHosts.Of(source.Id));
        }
    }

    [Fact]
    public void All_hosts_are_the_union_of_what_the_sources_declare() =>
        Assert.Equal(["upload.wikimedia.org", "thumb.wikimedia.org"], MediaHosts.All);

    [Theory]
    [InlineData("https://upload.wikimedia.org/wikipedia/commons/a/ab/Stone.jpg")]
    [InlineData("https://thumb.wikimedia.org/wikipedia/commons/thumb/a/ab/Stone.jpg/960px-Stone.jpg")]
    public void An_image_on_a_host_its_source_declares_is_served(string address) =>
        Assert.True(MediaHosts.Serves(WikipediaSource.Id, new Uri(address)));

    [Theory]
    [InlineData("https://example.com/Stone.jpg")]
    [InlineData("https://commons.wikimedia.org/Stone.jpg")]
    [InlineData("https://upload.wikimedia.org.example.com/Stone.jpg")]
    [InlineData("https://thumb.wikimedia.org.example.com/Stone.jpg")]
    [InlineData("http://thumb.wikimedia.org/Stone.jpg")]
    [InlineData("http://upload.wikimedia.org/Stone.jpg")]
    [InlineData("https://upload.wikimedia.org:8443/Stone.jpg")]
    [InlineData("https://someone@upload.wikimedia.org/Stone.jpg")]
    public void An_image_anywhere_else_is_not(string address) =>
        Assert.False(MediaHosts.Serves(WikipediaSource.Id, new Uri(address)));

    [Fact]
    public void A_source_cant_serve_from_a_host_another_source_declares() =>
        Assert.False(MediaHosts.Serves(ZoteroSource.Id, new Uri("https://upload.wikimedia.org/wikipedia/commons/a/ab/Stone.jpg")));
}
