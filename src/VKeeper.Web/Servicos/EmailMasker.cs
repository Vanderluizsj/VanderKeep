namespace VKeeper.Web.Servicos;

public static class EmailMasker
{
    public static string? Mask(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var trimmed = email.Trim();
        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex == trimmed.Length - 1 || trimmed.LastIndexOf('@') != atIndex)
        {
            return null;
        }

        var localPart = trimmed[..atIndex];
        var domainPart = trimmed[(atIndex + 1)..];
        if (string.IsNullOrWhiteSpace(domainPart))
        {
            return null;
        }

        var visiblePrefixLength = localPart.Length switch
        {
            >= 4 => 3,
            >= 2 => 1,
            _ => 0
        };

        var prefix = visiblePrefixLength > 0 ? localPart[..visiblePrefixLength] : string.Empty;
        return $"{prefix}*****@{domainPart}";
    }
}
