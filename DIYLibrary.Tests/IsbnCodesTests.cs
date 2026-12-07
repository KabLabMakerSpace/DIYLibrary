using DIYLibrary.Web.Services;

namespace DIYLibrary.Tests;

public sealed class IsbnCodesTests
{
    [Theory]
    [InlineData("0-8044-2957-X", "080442957X")]
    [InlineData("080442957x", "080442957X")]
    [InlineData(" 978 0 465 05065 9 ", "9780465050659")]
    public void Compact_drops_hyphens_and_spaces_and_uppercases_x(string raw, string expected)
    {
        Assert.Equal(expected, IsbnCodes.Compact(raw));
    }

    [Fact]
    public void A_valid_isbn10_and_its_isbn13_are_equivalent()
    {
        Assert.Equal(["080442957X", "9780804429573"], IsbnCodes.EquivalentIsbns("0-8044-2957-x"));
        Assert.Equal(["9780804429573", "080442957X"], IsbnCodes.EquivalentIsbns("9780804429573"));
        Assert.Equal(["9780465050659", "0465050654"], IsbnCodes.EquivalentIsbns("978-0-465-05065-9"));
        Assert.Equal(["0465050654", "9780465050659"], IsbnCodes.EquivalentIsbns("0465050654"));
    }

    [Fact]
    public void An_ordinary_barcode_is_not_rewritten_as_an_isbn()
    {
        Assert.Empty(IsbnCodes.EquivalentIsbns("B-2"));
        Assert.Empty(IsbnCodes.EquivalentIsbns("04TAGONLY000001"));
        Assert.Empty(IsbnCodes.EquivalentIsbns("0804429570"));
        Assert.Empty(IsbnCodes.EquivalentIsbns("4006381333931"));
        Assert.Empty(IsbnCodes.EquivalentIsbns("400-6381333931"));
    }

    [Fact]
    public void An_isbn13_outside_the_978_group_has_no_isbn10()
    {
        Assert.Equal(["9791036300004"], IsbnCodes.EquivalentIsbns("9791036300004"));
    }
}
