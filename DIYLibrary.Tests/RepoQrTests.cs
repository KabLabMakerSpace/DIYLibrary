using DIYLibrary.Web.Services;

namespace DIYLibrary.Tests;

public sealed class RepoQrTests
{
    [Fact]
    public void Markup_is_a_dark_on_light_svg_for_the_repository_url()
    {
        var svg = RepoQr.Markup;

        Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
        Assert.Contains("viewBox=", svg, StringComparison.Ordinal);
        Assert.Contains("#000000", svg, StringComparison.Ordinal);
        Assert.Contains("#FFFFFF", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("<?xml", svg, StringComparison.Ordinal);
        Assert.Equal(svg, RepoQr.Create(RepoQr.Url));
    }

    [Fact]
    public void A_different_url_draws_a_different_code()
    {
        var repo = RepoQr.Create(RepoQr.Url);
        var other = RepoQr.Create("https://github.com/KabLabMakerSpace/DIYLibrary/tree/main");

        Assert.NotEqual(repo, other);
    }
}
