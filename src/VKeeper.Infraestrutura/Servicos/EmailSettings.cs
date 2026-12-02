using System.Net.Mail;
using MimeKit;

namespace VKeeper.Infraestrutura.Servicos;

public sealed class EmailSettings
{
    public const string SectionName = "Email";

    public string SmtpHost { get; set; } = string.Empty;

    public int SmtpPort { get; set; } = 587;

    public bool UseStartTls { get; set; } = true;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "VKeeper";

    public string PublicBaseUrl { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SmtpHost) &&
        SmtpPort is > 0 and <= 65535 &&
        IsValidEmailAddress(FromAddress);

    private static bool IsValidEmailAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        var trimmed = address.Trim();
        return MailAddress.TryCreate(trimmed, out var mailAddress) &&
               string.Equals(mailAddress.Address, trimmed, StringComparison.OrdinalIgnoreCase) &&
               MailboxAddress.TryParse(trimmed, out _);
    }
}
