using System.Collections.Concurrent;
using VKeeper.Aplicacao.Comum;

namespace VKeeper.TestesIntegracao.Infraestrutura;

public sealed record SentPasswordResetEmail(
    string RecipientEmail,
    string RecipientName,
    string ResetUrl);

public sealed record SentCollaboratorInvitationEmail(
    string RecipientEmail,
    string? RecipientName,
    string InviterName,
    string NoteTitle,
    string InviteUrl,
    bool RecipientHasAccount);

public sealed class FakeEmailService : IEmailService
{
    private readonly ConcurrentQueue<SentPasswordResetEmail> _sentEmails = new();
    private readonly ConcurrentQueue<SentCollaboratorInvitationEmail> _sentInvitations = new();
    private Exception? _nextException;

    public IReadOnlyCollection<SentPasswordResetEmail> SentEmails => _sentEmails.ToArray();

    public IReadOnlyCollection<SentCollaboratorInvitationEmail> SentInvitations => _sentInvitations.ToArray();

    public void FailNextSendWith(Exception exception)
    {
        _nextException = exception;
    }

    public Task SendPasswordResetAsync(
        string recipientEmail,
        string recipientName,
        string resetUrl,
        CancellationToken cancellationToken = default)
    {
        var exceptionToThrow = Interlocked.Exchange(ref _nextException, null);
        if (exceptionToThrow is not null)
        {
            throw exceptionToThrow;
        }

        _sentEmails.Enqueue(new SentPasswordResetEmail(recipientEmail, recipientName, resetUrl));
        return Task.CompletedTask;
    }

    public Task SendCollaboratorInvitationAsync(
        string recipientEmail,
        string? recipientName,
        string inviterName,
        string noteTitle,
        string inviteUrl,
        bool recipientHasAccount,
        CancellationToken cancellationToken = default)
    {
        var exceptionToThrow = Interlocked.Exchange(ref _nextException, null);
        if (exceptionToThrow is not null)
        {
            throw exceptionToThrow;
        }

        _sentInvitations.Enqueue(new SentCollaboratorInvitationEmail(
            recipientEmail,
            recipientName,
            inviterName,
            noteTitle,
            inviteUrl,
            recipientHasAccount));
        return Task.CompletedTask;
    }

    public SentPasswordResetEmail? GetLatestFor(string recipientEmail)
    {
        return _sentEmails
            .Reverse()
            .FirstOrDefault(e => string.Equals(e.RecipientEmail, recipientEmail, StringComparison.OrdinalIgnoreCase));
    }

    public SentCollaboratorInvitationEmail? GetLatestInvitationFor(string recipientEmail)
    {
        return _sentInvitations
            .Reverse()
            .FirstOrDefault(e => string.Equals(e.RecipientEmail, recipientEmail, StringComparison.OrdinalIgnoreCase));
    }

    public void Clear()
    {
        Interlocked.Exchange(ref _nextException, null);
        while (_sentEmails.TryDequeue(out _))
        {
        }

        while (_sentInvitations.TryDequeue(out _))
        {
        }
    }
}
