namespace VKeeper.Aplicacao.Comum;

public interface IEmailService
{
    Task SendPasswordResetAsync(
        string recipientEmail,
        string recipientName,
        string resetUrl,
        CancellationToken cancellationToken = default);
}
