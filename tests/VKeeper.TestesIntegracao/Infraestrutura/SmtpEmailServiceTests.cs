using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using VKeeper.Infraestrutura.Servicos;

namespace VKeeper.TestesIntegracao.Infraestrutura;

public sealed class SmtpEmailServiceTests
{
    [Fact]
    public void EmailSettings_IsConfigured_ShouldValidateRequiredFieldsPortRangeAndFromAddressFormat()
    {
        Assert.False(new EmailSettings().IsConfigured);

        Assert.False(new EmailSettings
        {
            SmtpHost = "smtp.example.com",
            SmtpPort = 0,
            FromAddress = "noreply@example.com"
        }.IsConfigured);

        Assert.False(new EmailSettings
        {
            SmtpHost = "smtp.example.com",
            SmtpPort = 587,
            FromAddress = "endereco-invalido"
        }.IsConfigured);

        Assert.True(new EmailSettings
        {
            SmtpHost = "smtp.example.com",
            SmtpPort = 587,
            FromAddress = "noreply@example.com"
        }.IsConfigured);
    }

    [Fact]
    public async Task SendPasswordResetAsync_WhenUnconfiguredInDevelopment_ShouldEmitSanitizedFallbackWarningLog()
    {
        var logger = new CapturingLogger<SmtpEmailService>();
        var service = new SmtpEmailService(
            Options.Create(new EmailSettings()),
            Options.Create(new EmailDeliveryOptions { AllowDevelopmentLogFallback = true }),
            logger);

        await service.SendPasswordResetAsync(
            "usuario@vkeeper.local",
            "Maria",
            "https://localhost/Account/ResetPassword?userId=123&code=abc");

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("[DEV EMAIL FALLBACK]", entry.Message);
        Assert.Contains("usuario@vkeeper.local", entry.Message);
        Assert.Contains("https://localhost/Account/ResetPassword?userId=123&code=abc", entry.Message);
    }

    [Fact]
    public async Task SendPasswordResetAsync_WhenUnconfiguredOutsideDevelopment_ShouldThrowInvalidOperationException()
    {
        var logger = new CapturingLogger<SmtpEmailService>();
        var service = new SmtpEmailService(
            Options.Create(new EmailSettings()),
            Options.Create(new EmailDeliveryOptions { AllowDevelopmentLogFallback = false }),
            logger);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendPasswordResetAsync(
                "usuario@vkeeper.local",
                "Maria",
                "https://vkeeper.example.com/Account/ResetPassword?userId=123&code=abc"));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.DoesNotContain("code=abc", entry.Message);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("/Account/ResetPassword?code=abc")]
    [InlineData("ftp://example.com/reset")]
    public async Task SendPasswordResetAsync_WithNonHttpAbsoluteUrl_ShouldThrowArgumentException(string invalidUrl)
    {
        var service = new SmtpEmailService(
            Options.Create(new EmailSettings()),
            Options.Create(new EmailDeliveryOptions { AllowDevelopmentLogFallback = true }),
            new CapturingLogger<SmtpEmailService>());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SendPasswordResetAsync("usuario@vkeeper.local", "Maria", invalidUrl));
    }

    [Fact]
    public void BuildPasswordResetMessage_ShouldHtmlEncodeBodyAndStripCrLfFromHeaders()
    {
        var settings = new EmailSettings
        {
            SmtpHost = "smtp.example.com",
            SmtpPort = 587,
            FromAddress = "noreply@vkeeper.example\r\n",
            FromName = "VKeeper\r\nInjected"
        };

        var service = new SmtpEmailService(
            Options.Create(settings),
            Options.Create(new EmailDeliveryOptions()),
            new CapturingLogger<SmtpEmailService>());

        var message = service.BuildPasswordResetMessage(
            "victim@vkeeper.local\r\n",
            "<script>alert('xss')</script>\r\nInjected",
            "https://vkeeper.example/Account/ResetPassword?userId=123&code=abc");

        var from = Assert.Single(message.From.Mailboxes);
        var to = Assert.Single(message.To.Mailboxes);
        Assert.DoesNotContain("\r", from.Name);
        Assert.DoesNotContain("\n", from.Name);
        Assert.DoesNotContain("\r", to.Name);
        Assert.DoesNotContain("\n", to.Name);
        Assert.DoesNotContain("\r", to.Address);
        Assert.DoesNotContain("\n", to.Address);

        var htmlBody = message.HtmlBody;
        Assert.NotNull(htmlBody);
        Assert.DoesNotContain("<script>alert('xss')</script>", htmlBody);
        Assert.Contains("&lt;script&gt;alert(&#39;xss&#39;)&lt;/script&gt;", htmlBody);
        Assert.Contains("userId=123&amp;code=abc", htmlBody);
    }

    [Fact]
    public void BuildCollaboratorInvitationMessage_ShouldEncodeHtmlStripCrLfAndAdaptCta()
    {
        var settings = new EmailSettings
        {
            SmtpHost = "smtp.example.com",
            SmtpPort = 587,
            FromAddress = "noreply@vkeeper.example",
            FromName = "VKeeper"
        };

        var service = new SmtpEmailService(
            Options.Create(settings),
            Options.Create(new EmailDeliveryOptions()),
            new CapturingLogger<SmtpEmailService>());

        var longTitle = "<script>alert(1)</script> " + new string('A', 100);
        var messageForNewUser = service.BuildCollaboratorInvitationMessage(
            "novo@vkeeper.local\r\n",
            null,
            "<b>Dono</b>\r\nInjected",
            longTitle,
            "https://vkeeper.example/Invites/Open/token123",
            recipientHasAccount: false);

        Assert.DoesNotContain("\r", messageForNewUser.Subject);
        Assert.DoesNotContain("\n", messageForNewUser.Subject);
        Assert.Contains("Criar conta e acessar nota", messageForNewUser.HtmlBody);
        Assert.DoesNotContain("<script>alert(1)</script>", messageForNewUser.HtmlBody);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", messageForNewUser.HtmlBody);
        Assert.Contains("&lt;b&gt;Dono&lt;/b&gt;", messageForNewUser.HtmlBody);

        var messageForExisting = service.BuildCollaboratorInvitationMessage(
            "existente@vkeeper.local",
            "Carlos",
            "Ana",
            "Lista de Compras",
            "https://vkeeper.example/Invites/Open/token456",
            recipientHasAccount: true);

        Assert.Contains("Abrir nota no VKeeper", messageForExisting.HtmlBody);
        Assert.Contains("Carlos", messageForExisting.HtmlBody);
    }

    [Fact]
    public async Task SendCollaboratorInvitationAsync_WhenUnconfiguredInDevelopment_ShouldLogFallback()
    {
        var logger = new CapturingLogger<SmtpEmailService>();
        var service = new SmtpEmailService(
            Options.Create(new EmailSettings()),
            Options.Create(new EmailDeliveryOptions { AllowDevelopmentLogFallback = true }),
            logger);

        await service.SendCollaboratorInvitationAsync(
            "convidado@vkeeper.local",
            null,
            "Ana",
            "Lista de Compras",
            "https://localhost/Invites/Open/token123",
            recipientHasAccount: false);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains("[DEV EMAIL FALLBACK]", entry.Message);
        Assert.Contains("https://localhost/Invites/Open/token123", entry.Message);
    }

    [Theory]
    [InlineData(465, true, SecureSocketOptions.SslOnConnect)]
    [InlineData(465, false, SecureSocketOptions.SslOnConnect)]
    [InlineData(587, true, SecureSocketOptions.StartTls)]
    [InlineData(587, false, SecureSocketOptions.Auto)]
    public void ResolveSocketOptions_ShouldMapPortAndStartTlsCorrectly(
        int port,
        bool useStartTls,
        SecureSocketOptions expected)
    {
        var resolved = SmtpEmailService.ResolveSocketOptions(port, useStartTls);
        Assert.Equal(expected, resolved);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
