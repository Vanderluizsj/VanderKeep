namespace VKeeper.Web.ViewModels.Invites;

public sealed class WrongAccountInviteViewModel
{
    public string MaskedInvitedEmail { get; init; } = string.Empty;

    public string MaskedCurrentEmail { get; init; } = string.Empty;

    public string Token { get; init; } = string.Empty;
}
