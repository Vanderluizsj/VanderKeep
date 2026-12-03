namespace VKeeper.Aplicacao.Comum;

public interface IEmailService
{
    Task SendPasswordResetAsync(
        string recipientEmail,
        string recipientName,
        string resetUrl,
        CancellationToken cancellationToken = default);

    Task SendCollaboratorInvitationAsync(
        string recipientEmail,
        string? recipientName,
        string inviterName,
        string noteTitle,
        string inviteUrl,
        bool recipientHasAccount,
        CancellationToken cancellationToken = default);
}
