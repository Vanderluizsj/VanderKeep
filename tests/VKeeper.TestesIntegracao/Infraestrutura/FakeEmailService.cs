using System.Collections.Concurrent;
using VKeeper.Aplicacao.Comum;

namespace VKeeper.TestesIntegracao.Infraestrutura;

public sealed record SentPasswordResetEmail(
    string RecipientEmail,
    string RecipientName,
    string ResetUrl);

public sealed class FakeEmailService : IEmailService
{
    private readonly ConcurrentQueue<SentPasswordResetEmail> _sentEmails = new();
    private Exception? _nextException;

    public IReadOnlyCollection<SentPasswordResetEmail> SentEmails => _sentEmails.ToArray();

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

    public SentPasswordResetEmail? GetLatestFor(string recipientEmail)
    {
        return _sentEmails
            .Reverse()
            .FirstOrDefault(e => string.Equals(e.RecipientEmail, recipientEmail, StringComparison.OrdinalIgnoreCase));
    }

    public void Clear()
    {
        Interlocked.Exchange(ref _nextException, null);
        while (_sentEmails.TryDequeue(out _))
        {
        }
    }
}
