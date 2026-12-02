using VKeeper.Web.Servicos;

namespace VKeeper.TestesIntegracao.Web;

public sealed class EmailMaskerTests
{
    [Theory]
    [InlineData("vanderluizsj@gmail.com", "van*****@gmail.com")]
    [InlineData("  maria.silva@exemplo.com  ", "mar*****@exemplo.com")]
    [InlineData("abcd@dominio.org", "abc*****@dominio.org")]
    [InlineData("ana@gmail.com", "a*****@gmail.com")]
    [InlineData("ab@x.com", "a*****@x.com")]
    [InlineData("a@x.com", "*****@x.com")]
    public void Mask_WithValidEmail_ShouldMaskLocalPartPreservingDomain(string input, string expected)
    {
        var masked = EmailMasker.Mask(input);

        Assert.Equal(expected, masked);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sem-arroba")]
    [InlineData("@dominio.com")]
    [InlineData("usuario@")]
    [InlineData("a@b@c.com")]
    public void Mask_WithInvalidEmail_ShouldReturnNull(string? input)
    {
        Assert.Null(EmailMasker.Mask(input));
    }
}
