using LastPageBy.Core.Books;

namespace LastPageBy.Tests;

public class IsbnTests
{
    [Theory]
    [InlineData("9780441013593", "9780441013593")]
    [InlineData("978-0-441-01359-3", "9780441013593")]
    [InlineData("0441013597", "9780441013593")] // the older form of the same book
    [InlineData("0-8044-2957-X", "9780804429573")]
    [InlineData("080442957x", "9780804429573")]
    [InlineData(" 9791032305690 ", "9791032305690")]
    public void Valid_isbns_become_thirteen_digits(string text, string expected) =>
        Assert.Equal(expected, Isbn.ToIsbn13(text));

    [Theory]
    [InlineData("9780441013594")] // wrong last digit
    [InlineData("0441013598")]
    [InlineData("5000159484695")] // a chocolate bar
    [InlineData("1984")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_refused(string? text) => Assert.Null(Isbn.ToIsbn13(text));

    [Theory]
    [InlineData("9780441013594", true)]
    [InlineData("0441013598", true)]
    [InlineData("1984", false)]
    [InlineData("Dune", false)]
    public void Mistyped_isbns_are_told_apart_from_titles(string text, bool expected) =>
        Assert.Equal(expected, Isbn.LooksLikeIsbn(text));
}
