using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using VKeeper.Aplicacao.Comum;

namespace VKeeper.Infraestrutura.Servicos;

public sealed class SmtpEmailService : IEmailService
{
    private const int SmtpTimeoutMilliseconds = 15_000;

    private readonly EmailSettings _settings;
    private readonly EmailDeliveryOptions _deliveryOptions;
    private readonly ILogger<SmtpEmailService> _logger;

    public SmtpEmailService(
        IOptions<EmailSettings> settings,
        IOptions<EmailDeliveryOptions> deliveryOptions,
        ILogger<SmtpEmailService> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(deliveryOptions);
        ArgumentNullException.ThrowIfNull(logger);

        _settings = settings.Value;
        _deliveryOptions = deliveryOptions.Value;
        _logger = logger;
    }

    public async Task SendPasswordResetAsync(
        string recipientEmail,
        string recipientName,
        string resetUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(resetUrl);

        var safeResetUrl = ValidateAndSanitizeUrl(resetUrl, nameof(resetUrl));
        var safeRecipientEmail = SanitizeHeaderValue(recipientEmail);
        var safeRecipientName = SanitizeHeaderValue(string.IsNullOrWhiteSpace(recipientName) ? "Usuário" : recipientName);

        if (!_settings.IsConfigured)
        {
            if (_deliveryOptions.AllowDevelopmentLogFallback)
            {
                _logger.LogWarning(
                    "[DEV EMAIL FALLBACK] SMTP não configurado. Link de redefinição de senha para {RecipientEmail}: {ResetUrl}",
                    safeRecipientEmail,
                    safeResetUrl);
                return;
            }

            _logger.LogError("SMTP email settings are not configured. Password reset email could not be sent.");
            throw new InvalidOperationException("SMTP email settings are not configured.");
        }

        var message = BuildPasswordResetMessage(safeRecipientEmail, safeRecipientName, safeResetUrl);
        await SendMimeMessageAsync(message, cancellationToken);
        _logger.LogInformation("Password reset email sent successfully via SMTP.");
    }

    public async Task SendCollaboratorInvitationAsync(
        string recipientEmail,
        string? recipientName,
        string inviterName,
        string noteTitle,
        string inviteUrl,
        bool recipientHasAccount,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteUrl);

        var safeInviteUrl = ValidateAndSanitizeUrl(inviteUrl, nameof(inviteUrl));
        var safeRecipientEmail = SanitizeHeaderValue(recipientEmail);
        var safeInviterName = SanitizeHeaderValue(string.IsNullOrWhiteSpace(inviterName) ? "Um usuário do VKeeper" : inviterName);
        var safeNoteTitle = SanitizeHeaderValue(string.IsNullOrWhiteSpace(noteTitle) ? "Nota compartilhada" : noteTitle);

        if (!_settings.IsConfigured)
        {
            if (_deliveryOptions.AllowDevelopmentLogFallback)
            {
                _logger.LogWarning(
                    "[DEV EMAIL FALLBACK] SMTP não configurado. Convite de colaboração para {RecipientEmail} na nota \"{NoteTitle}\": {InviteUrl}",
                    safeRecipientEmail,
                    safeNoteTitle,
                    safeInviteUrl);
                return;
            }

            _logger.LogError("SMTP email settings are not configured. Collaborator invitation email could not be sent.");
            throw new InvalidOperationException("SMTP email settings are not configured.");
        }

        try
        {
            var message = BuildCollaboratorInvitationMessage(
                safeRecipientEmail,
                recipientName,
                safeInviterName,
                safeNoteTitle,
                safeInviteUrl,
                recipientHasAccount);

            await SendMimeMessageAsync(message, cancellationToken);
            _logger.LogInformation("Collaborator invitation email sent successfully via SMTP.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to send collaborator invitation email via SMTP.");
            throw;
        }
    }

    internal MimeMessage BuildPasswordResetMessage(string recipientEmail, string recipientName, string resetUrl)
    {
        var safeResetUrl = ValidateAndSanitizeUrl(resetUrl, nameof(resetUrl));
        var safeRecipientEmail = SanitizeHeaderValue(recipientEmail);
        var safeRecipientName = SanitizeHeaderValue(string.IsNullOrWhiteSpace(recipientName) ? "Usuário" : recipientName);
        var fromName = SanitizeHeaderValue(string.IsNullOrWhiteSpace(_settings.FromName) ? "VKeeper" : _settings.FromName);
        var fromAddress = SanitizeHeaderValue(_settings.FromAddress);

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(fromName, fromAddress));
        message.To.Add(new MailboxAddress(safeRecipientName, safeRecipientEmail));
        message.Subject = "Redefinição de senha — VKeeper";

        var encodedName = WebUtility.HtmlEncode(safeRecipientName);
        var encodedUrl = WebUtility.HtmlEncode(safeResetUrl);

        var bodyBuilder = new BodyBuilder
        {
            TextBody = $"""
                        Olá, {safeRecipientName}!

                        Recebemos uma solicitação para redefinir a senha da sua conta no VKeeper.
                        Acesse o link abaixo para criar uma nova senha (válido por 1 hora):

                        {safeResetUrl}

                        Se você não solicitou a redefinição de senha, ignore este e-mail. Sua senha atual permanecerá inalterada.

                        Equipe VKeeper
                        """,
            HtmlBody = $"""
                        <!DOCTYPE html>
                        <html lang="pt-BR">
                        <body style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Arial, sans-serif; color: #212529; line-height: 1.6; max-width: 600px; margin: 0 auto; padding: 24px;">
                            <h2 style="color: #0d6efd; margin-bottom: 16px;">VKeeper — Redefinição de senha</h2>
                            <p>Olá, <strong>{encodedName}</strong>!</p>
                            <p>Recebemos uma solicitação para redefinir a senha da sua conta no VKeeper.</p>
                            <p style="margin: 24px 0;">
                                <a href="{encodedUrl}" style="display: inline-block; background-color: #0d6efd; color: #ffffff; text-decoration: none; padding: 12px 24px; border-radius: 6px; font-weight: 600;">
                                    Criar nova senha
                                </a>
                            </p>
                            <p style="font-size: 0.9rem; color: #6c757d;">
                                Este link é válido por <strong>1 hora</strong> e pode ser utilizado apenas uma vez.
                            </p>
                            <p style="font-size: 0.9rem; color: #6c757d;">
                                Caso o botão não funcione, copie e cole o endereço abaixo no seu navegador:<br />
                                <a href="{encodedUrl}" style="color: #0d6efd; word-break: break-all;">{encodedUrl}</a>
                            </p>
                            <hr style="border: 0; border-top: 1px solid #dee2e6; margin: 24px 0;" />
                            <p style="font-size: 0.85rem; color: #6c757d;">
                                Se você não solicitou esta alteração, pode ignorar este e-mail com segurança. Sua senha atual continuará a mesma.
                            </p>
                        </body>
                        </html>
                        """
        };

        message.Body = bodyBuilder.ToMessageBody();
        return message;
    }

    internal MimeMessage BuildCollaboratorInvitationMessage(
        string recipientEmail,
        string? recipientName,
        string inviterName,
        string noteTitle,
        string inviteUrl,
        bool recipientHasAccount)
    {
        var safeInviteUrl = ValidateAndSanitizeUrl(inviteUrl, nameof(inviteUrl));
        var safeRecipientEmail = SanitizeHeaderValue(recipientEmail);
        var hasName = !string.IsNullOrWhiteSpace(recipientName);
        var safeRecipientName = hasName ? SanitizeHeaderValue(recipientName!) : string.Empty;
        var safeInviterName = SanitizeHeaderValue(string.IsNullOrWhiteSpace(inviterName) ? "Um usuário do VKeeper" : inviterName);
        var safeNoteTitle = SanitizeHeaderValue(string.IsNullOrWhiteSpace(noteTitle) ? "Nota compartilhada" : noteTitle);
        var subjectTitle = safeNoteTitle.Length > 80 ? $"{safeNoteTitle[..77]}..." : safeNoteTitle;
        var fromName = SanitizeHeaderValue(string.IsNullOrWhiteSpace(_settings.FromName) ? "VKeeper" : _settings.FromName);
        var fromAddress = SanitizeHeaderValue(_settings.FromAddress);

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(fromName, fromAddress));
        message.To.Add(new MailboxAddress(hasName ? safeRecipientName : safeRecipientEmail, safeRecipientEmail));
        message.Subject = $"{safeInviterName} compartilhou uma nota com você: {subjectTitle} — VKeeper";

        var greetingText = hasName ? $"Olá, {safeRecipientName}!" : "Olá!";
        var greetingHtml = hasName ? $"Olá, <strong>{WebUtility.HtmlEncode(safeRecipientName)}</strong>!" : "Olá!";
        var ctaLabel = recipientHasAccount ? "Abrir nota no VKeeper" : "Criar conta e acessar nota";
        var instructionText = recipientHasAccount
            ? "A nota já está disponível na sua conta do VKeeper. Acesse o link abaixo para visualizar e colaborar:"
            : "Você ainda não possui conta com este e-mail no VKeeper. Acesse o link abaixo para criar sua conta gratuita e visualizar a nota compartilhada:";
        var instructionHtml = WebUtility.HtmlEncode(instructionText);

        var encodedInviter = WebUtility.HtmlEncode(safeInviterName);
        var encodedTitle = WebUtility.HtmlEncode(safeNoteTitle);
        var encodedUrl = WebUtility.HtmlEncode(safeInviteUrl);
        var encodedCta = WebUtility.HtmlEncode(ctaLabel);

        var bodyBuilder = new BodyBuilder
        {
            TextBody = $"""
                        {greetingText}

                        {safeInviterName} adicionou você como colaborador na nota "{safeNoteTitle}" no VKeeper.

                        {instructionText}

                        {safeInviteUrl}

                        Você poderá visualizar e editar o conteúdo da nota junto com o proprietário.

                        Se você não esperava este convite, pode ignorar este e-mail com segurança.

                        Equipe VKeeper
                        """,
            HtmlBody = $"""
                        <!DOCTYPE html>
                        <html lang="pt-BR">
                        <body style="font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Arial, sans-serif; color: #212529; line-height: 1.6; max-width: 600px; margin: 0 auto; padding: 24px;">
                            <h2 style="color: #0d6efd; margin-bottom: 16px;">VKeeper — Nota compartilhada com você</h2>
                            <p>{greetingHtml}</p>
                            <p><strong>{encodedInviter}</strong> adicionou você como colaborador na nota <strong>&ldquo;{encodedTitle}&rdquo;</strong>.</p>
                            <p>{instructionHtml}</p>
                            <p style="margin: 24px 0;">
                                <a href="{encodedUrl}" style="display: inline-block; background-color: #0d6efd; color: #ffffff; text-decoration: none; padding: 12px 24px; border-radius: 6px; font-weight: 600;">
                                    {encodedCta}
                                </a>
                            </p>
                            <p style="font-size: 0.9rem; color: #6c757d;">
                                Caso o botão não funcione, copie e cole o endereço abaixo no seu navegador:<br />
                                <a href="{encodedUrl}" style="color: #0d6efd; word-break: break-all;">{encodedUrl}</a>
                            </p>
                            <hr style="border: 0; border-top: 1px solid #dee2e6; margin: 24px 0;" />
                            <p style="font-size: 0.85rem; color: #6c757d;">
                                Se você não esperava este convite, pode ignorar este e-mail com segurança.
                            </p>
                        </body>
                        </html>
                        """
        };

        message.Body = bodyBuilder.ToMessageBody();
        return message;
    }

    private async Task SendMimeMessageAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient
        {
            Timeout = SmtpTimeoutMilliseconds
        };

        var socketOptions = ResolveSocketOptions(_settings.SmtpPort, _settings.UseStartTls);
        await client.ConnectAsync(_settings.SmtpHost.Trim(), _settings.SmtpPort, socketOptions, cancellationToken);

        if (!string.IsNullOrWhiteSpace(_settings.Username))
        {
            var password = _settings.Password.Trim('\r', '\n');
            await client.AuthenticateAsync(_settings.Username.Trim(), password, cancellationToken);
        }

        await client.SendAsync(new SmtpSendRequest(message), cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }

    internal static SecureSocketOptions ResolveSocketOptions(int port, bool useStartTls)
    {
        if (port == 465)
        {
            return SecureSocketOptions.SslOnConnect;
        }

        return useStartTls
            ? SecureSocketOptions.StartTls
            : SecureSocketOptions.Auto;
    }

    private static string ValidateAndSanitizeUrl(string url, string paramName)
    {
        var sanitized = SanitizeHeaderValue(url);
        if (!Uri.TryCreate(sanitized, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("The action URL must be an absolute HTTP or HTTPS URI.", paramName);
        }

        return uri.AbsoluteUri;
    }

    private static string SanitizeHeaderValue(string value)
    {
        return value.Replace("\r", string.Empty, StringComparison.Ordinal)
                    .Replace("\n", string.Empty, StringComparison.Ordinal)
                    .Trim();
    }
}
