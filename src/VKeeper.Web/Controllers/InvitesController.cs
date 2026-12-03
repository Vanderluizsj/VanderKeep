using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VKeeper.Aplicacao.Notas.Colaboradores;
using VKeeper.Infraestrutura.Identity;
using VKeeper.Web.Servicos;
using VKeeper.Web.ViewModels.Invites;

namespace VKeeper.Web.Controllers;

public sealed class InvitesController : Controller
{
    private readonly INoteCollaboratorService _collaboratorService;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ILogger<InvitesController> _logger;

    public InvitesController(
        INoteCollaboratorService collaboratorService,
        SignInManager<ApplicationUser> signInManager,
        ILogger<InvitesController> logger)
    {
        _collaboratorService = collaboratorService;
        _signInManager = signInManager;
        _logger = logger;
    }

    [HttpGet("Invites/Open/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting("InviteOpenPolicy")]
    public async Task<IActionResult> Open(string token, CancellationToken cancellationToken)
    {
        SetNoStoreHeaders();

        var result = await _collaboratorService.ResolveInvitationAsync(token, cancellationToken);
        if (result.IsFailure)
        {
            return RenderInvalidInvite();
        }

        var resolution = result.Value;
        switch (resolution.Status)
        {
            case InvitationResolutionStatus.ReadyToOpen when resolution.NoteId.HasValue:
                return RedirectToAction("Details", "Notes", new { id = resolution.NoteId.Value });

            case InvitationResolutionStatus.RequiresLogin when resolution.NoteId.HasValue:
                TempData["InfoMessage"] = "Entre na sua conta para visualizar a nota compartilhada com você.";
                return RedirectToAction(
                    "Login",
                    "Account",
                    new { returnUrl = Url.Action("Details", "Notes", new { id = resolution.NoteId.Value }) });

            case InvitationResolutionStatus.RequiresRegistration when resolution.NoteId.HasValue:
                TempData["InvitedEmail"] = resolution.InvitedEmail;
                TempData["InfoMessage"] = "Crie sua conta com o e-mail convidado para acessar a nota compartilhada.";
                return RedirectToAction(
                    "Register",
                    "Account",
                    new { returnUrl = Url.Action("Details", "Notes", new { id = resolution.NoteId.Value }) });

            case InvitationResolutionStatus.WrongAccount:
                return View("WrongAccount", new WrongAccountInviteViewModel
                {
                    MaskedInvitedEmail = EmailMasker.Mask(resolution.InvitedEmail) ?? string.Empty,
                    MaskedCurrentEmail = EmailMasker.Mask(resolution.CurrentUserEmail) ?? string.Empty,
                    Token = token
                });

            default:
                return RenderInvalidInvite();
        }
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> SwitchAccount(string? token)
    {
        SetNoStoreHeaders();

        await _signInManager.SignOutAsync();
        _logger.LogInformation("User signed out to open a collaborator invitation with another account.");

        if (!string.IsNullOrWhiteSpace(token))
        {
            return RedirectToAction(nameof(Open), new { token = token.Trim() });
        }

        return RedirectToAction("Login", "Account");
    }

    private IActionResult RenderInvalidInvite()
    {
        if (HttpContext.Features.Get<IStatusCodePagesFeature>() is { } statusCodePagesFeature)
        {
            statusCodePagesFeature.Enabled = false;
        }

        Response.StatusCode = StatusCodes.Status404NotFound;
        return View("Invalid");
    }

    private void SetNoStoreHeaders()
    {
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}
