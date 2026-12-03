using System.Buffers.Text;
using System.Net.Mail;
using System.Security.Cryptography;
using VKeeper.Dominio.Comum;
using VKeeper.Dominio.Excecoes;

namespace VKeeper.Dominio.Entidades;

public sealed class NoteCollaborator : BaseEntity
{
    public const int MaxEmailLength = 256;
    public const int MaxTokenLength = 64;
    public const int TokenByteLength = 32;

    private NoteCollaborator()
    {
    }

    public NoteCollaborator(
        Guid noteId,
        string email,
        Guid? userId,
        Guid invitedByUserId,
        DateTime utcNow)
    {
        if (noteId == Guid.Empty)
        {
            throw new DomainException("Collaborator note identifier cannot be empty.");
        }

        if (invitedByUserId == Guid.Empty)
        {
            throw new DomainException("Inviter user identifier cannot be empty.");
        }

        if (userId.HasValue && userId.Value == Guid.Empty)
        {
            throw new DomainException("Collaborator user identifier cannot be empty.");
        }

        var sanitizedEmail = ValidateAndSanitizeEmail(email);

        NoteId = noteId;
        UserId = userId;
        InvitedByUserId = invitedByUserId;
        Email = sanitizedEmail;
        NormalizedEmail = NormalizeEmail(sanitizedEmail);
        InvitationToken = GenerateInvitationToken();
        AcceptedAtUtc = userId.HasValue ? utcNow : null;
        SetCreatedAudit(utcNow);
    }

    public Guid NoteId { get; private set; }

    public Guid? UserId { get; private set; }

    public Guid InvitedByUserId { get; private set; }

    public string Email { get; private set; } = string.Empty;

    public string NormalizedEmail { get; private set; } = string.Empty;

    public string InvitationToken { get; private set; } = string.Empty;

    public DateTime? AcceptedAtUtc { get; private set; }

    public bool IsPending => !UserId.HasValue;

    public Note Note { get; private set; } = null!;

    public void LinkUser(Guid userId, DateTime utcNow)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("Collaborator user identifier cannot be empty.");
        }

        if (UserId.HasValue)
        {
            if (UserId.Value == userId)
            {
                return;
            }

            throw new DomainException("Collaborator is already linked to a different user.");
        }

        UserId = userId;
        AcceptedAtUtc = utcNow;
        SetUpdatedAudit(utcNow);
    }

    public static string NormalizeEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return string.Empty;
        }

        return email.Trim().ToUpperInvariant();
    }

    public static string GenerateInvitationToken()
    {
        Span<byte> buffer = stackalloc byte[TokenByteLength];
        RandomNumberGenerator.Fill(buffer);
        return Base64Url.EncodeToString(buffer);
    }

    private static string ValidateAndSanitizeEmail(string email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new DomainException("Collaborator email is required.");
        }

        var trimmed = email.Trim();
        if (trimmed.Length > MaxEmailLength)
        {
            throw new DomainException($"Collaborator email cannot exceed {MaxEmailLength} characters.");
        }

        if (trimmed.Contains('\r') || trimmed.Contains('\n') || trimmed.Any(char.IsWhiteSpace) ||
            trimmed.IndexOfAny([',', ';', '<', '>', '"', '(', ')']) >= 0)
        {
            throw new DomainException("Collaborator email contains invalid characters.");
        }

        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex != trimmed.LastIndexOf('@') || atIndex >= trimmed.Length - 1)
        {
            throw new DomainException("Collaborator email format is invalid.");
        }

        var domainPart = trimmed[(atIndex + 1)..];
        var dotIndex = domainPart.IndexOf('.');
        if (dotIndex <= 0 || dotIndex >= domainPart.Length - 1 || domainPart.Contains("..", StringComparison.Ordinal))
        {
            throw new DomainException("Collaborator email format is invalid.");
        }

        if (!MailAddress.TryCreate(trimmed, out var parsed) ||
            !string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("Collaborator email format is invalid.");
        }

        return trimmed.ToLowerInvariant();
    }
}
