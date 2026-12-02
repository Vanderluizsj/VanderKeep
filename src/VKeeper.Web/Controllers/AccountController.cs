using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using VKeeper.Aplicacao.Comum;
using VKeeper.Infraestrutura.Identity;
using VKeeper.Infraestrutura.Servicos;
using VKeeper.Web.Servicos;
using VKeeper.Web.ViewModels.Account;

namespace VKeeper.Web.Controllers;

public sealed class AccountController : Controller
{
    private const string InvalidLoginMessage = "E-mail ou senha inválidos.";
    private const string InvalidResetLinkMessage = "Este link de redefinição é inválido ou expirou. Solicite um novo link.";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IEmailService _emailService;
    private readonly EmailSettings _emailSettings;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        IEmailService emailService,
        IOptions<EmailSettings> emailSettings,
        ILogger<AccountController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _emailService = emailService;
        _emailSettings = emailSettings.Value;
        _logger = logger;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Register(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToLocal(returnUrl);
        }

        return View(new RegisterViewModel
        {
            ReturnUrl = SanitizeReturnUrl(returnUrl)
        });
    }

    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        model.ReturnUrl = SanitizePostedReturnUrl(model.ReturnUrl);

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var normalizedEmail = model.Email.Trim();
        var displayName = model.DisplayName.Trim();

        if (string.IsNullOrWhiteSpace(displayName))
        {
            ModelState.AddModelError(nameof(model.DisplayName), "O nome é obrigatório.");
            return View(model);
        }

        var user = new ApplicationUser
        {
            UserName = normalizedEmail,
            Email = normalizedEmail,
            DisplayName = displayName
        };

        var result = await _userManager.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            foreach (var errorMessage in IdentityErrorTranslator.Translate(result.Errors))
            {
                ModelState.AddModelError(string.Empty, errorMessage);
            }

            return View(model);
        }

        await _signInManager.SignInAsync(user, isPersistent: false);
        _logger.LogInformation("New user account registered and signed in. UserId: {UserId}", user.Id);

        TempData["SuccessMessage"] = "Conta criada com sucesso! Bem-vindo ao VKeeper.";
        return RedirectToLocal(model.ReturnUrl);
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToLocal(returnUrl);
        }

        return View(new LoginViewModel
        {
            ReturnUrl = SanitizeReturnUrl(returnUrl)
        });
    }

    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        model.ReturnUrl = SanitizePostedReturnUrl(model.ReturnUrl);

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email);
        if (user is null)
        {
            _logger.LogWarning("Failed login attempt for unregistered account.");
            ModelState.AddModelError(string.Empty, InvalidLoginMessage);
            return View(model);
        }

        var signInResult = await _signInManager.PasswordSignInAsync(
            user,
            model.Password,
            model.RememberMe,
            lockoutOnFailure: true);

        if (signInResult.Succeeded)
        {
            _logger.LogInformation("User signed in successfully. UserId: {UserId}", user.Id);
            return RedirectToLocal(model.ReturnUrl);
        }

        if (signInResult.IsLockedOut)
        {
            _logger.LogWarning("User account locked out after repeated failed login attempts. UserId: {UserId}", user.Id);
            ModelState.AddModelError(
                string.Empty,
                "Conta temporariamente bloqueada por excesso de tentativas inválidas. Tente novamente em alguns minutos.");
            return View(model);
        }

        _logger.LogWarning("Failed login attempt due to invalid credentials. UserId: {UserId}", user.Id);
        ModelState.AddModelError(string.Empty, InvalidLoginMessage);
        return View(model);
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> Logout()
    {
        var userId = _userManager.GetUserId(User);
        await _signInManager.SignOutAsync();

        _logger.LogInformation("User signed out. UserId: {UserId}", userId);
        TempData["InfoMessage"] = "Você saiu da sua conta com segurança.";
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    [Authorize]
    public IActionResult ChangePassword()
    {
        return View(new ChangePasswordViewModel());
    }

    [HttpPost]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            await _signInManager.SignOutAsync();
            return RedirectToAction(nameof(Login));
        }

        var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Failed password change attempt. UserId: {UserId}", user.Id);
            foreach (var errorMessage in IdentityErrorTranslator.Translate(result.Errors))
            {
                ModelState.AddModelError(string.Empty, errorMessage);
            }

            return View(model);
        }

        await _signInManager.RefreshSignInAsync(user);
        _logger.LogInformation("User changed password successfully. UserId: {UserId}", user.Id);

        TempData["SuccessMessage"] = "Senha alterada com sucesso.";
        return RedirectToAction(nameof(ChangePassword));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPassword()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Notes");
        }

        return View(new ForgotPasswordViewModel());
    }

    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("ForgotPasswordPolicy")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model, CancellationToken cancellationToken)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToAction("Index", "Notes");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var email = model.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email);
        if (user is not null && !string.IsNullOrWhiteSpace(user.Email))
        {
            var rawToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            var encodedCode = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(rawToken));
            var resetUrl = BuildPasswordResetUrl(user.Id, encodedCode);

            if (!string.IsNullOrWhiteSpace(resetUrl))
            {
                try
                {
                    await _emailService.SendPasswordResetAsync(
                        user.Email,
                        user.DisplayName,
                        resetUrl,
                        cancellationToken);

                    _logger.LogInformation("Password reset email dispatched. UserId: {UserId}", user.Id);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "Failed to send password reset email. UserId: {UserId}", user.Id);
                }
            }
        }
        else
        {
            _logger.LogInformation("Password reset requested for unregistered account.");
        }

        TempData["MaskedResetEmail"] = EmailMasker.Mask(email);
        return RedirectToAction(nameof(ForgotPasswordConfirmation));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPasswordConfirmation()
    {
        ViewData["MaskedResetEmail"] = TempData["MaskedResetEmail"] as string;
        return View();
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ResetPassword(string? userId = null, string? code = null)
    {
        SetNoStoreHeaders();

        if (!Guid.TryParse(userId, out var parsedUserId) ||
            parsedUserId == Guid.Empty ||
            !TryDecodeToken(code, out _))
        {
            TempData["ErrorMessage"] = InvalidResetLinkMessage;
            return RedirectToAction(nameof(ForgotPassword));
        }

        return View(new ResetPasswordViewModel
        {
            UserId = parsedUserId.ToString("D"),
            Code = code!
        });
    }

    [HttpPost]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        SetNoStoreHeaders();

        if (!Guid.TryParse(model.UserId, out var parsedUserId) ||
            parsedUserId == Guid.Empty ||
            !TryDecodeToken(model.Code, out var decodedToken))
        {
            ModelState.Remove(nameof(model.UserId));
            ModelState.Remove(nameof(model.Code));
            ViewBag.ShowRequestNewLink = true;
            ModelState.AddModelError(string.Empty, InvalidResetLinkMessage);
            return View(model);
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var user = await _userManager.FindByIdAsync(parsedUserId.ToString("D"));
        if (user is null)
        {
            _logger.LogWarning("Password reset attempted for non-existent user id.");
            ViewBag.ShowRequestNewLink = true;
            ModelState.AddModelError(string.Empty, InvalidResetLinkMessage);
            return View(model);
        }

        var result = await _userManager.ResetPasswordAsync(user, decodedToken, model.NewPassword);
        if (!result.Succeeded)
        {
            _logger.LogWarning("Failed password reset attempt. UserId: {UserId}", user.Id);
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                ViewBag.ShowRequestNewLink = true;
            }

            foreach (var errorMessage in IdentityErrorTranslator.Translate(result.Errors))
            {
                ModelState.AddModelError(string.Empty, errorMessage);
            }

            return View(model);
        }

        // Clear any active lockout so the user can sign in immediately with the new password.
        if (await _userManager.IsLockedOutAsync(user) || await _userManager.GetAccessFailedCountAsync(user) > 0)
        {
            await _userManager.SetLockoutEndDateAsync(user, null);
            await _userManager.ResetAccessFailedCountAsync(user);
        }

        _logger.LogInformation("User reset password successfully. UserId: {UserId}", user.Id);
        TempData["SuccessMessage"] = "Senha redefinida com sucesso! Agora você já pode entrar com sua nova senha.";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied()
    {
        return RedirectToAction("HttpStatusCodeHandler", "Error", new { statusCode = StatusCodes.Status403Forbidden });
    }

    private string? BuildPasswordResetUrl(Guid userId, string encodedCode)
    {
        var routeValues = new { userId = userId.ToString("D"), code = encodedCode };

        if (!string.IsNullOrWhiteSpace(_emailSettings.PublicBaseUrl) &&
            Uri.TryCreate(_emailSettings.PublicBaseUrl.Trim(), UriKind.Absolute, out var publicBaseUri) &&
            (publicBaseUri.Scheme == Uri.UriSchemeHttp || publicBaseUri.Scheme == Uri.UriSchemeHttps))
        {
            var relativePath = Url.Action(nameof(ResetPassword), "Account", routeValues);
            if (!string.IsNullOrWhiteSpace(relativePath))
            {
                return new Uri(publicBaseUri, relativePath).AbsoluteUri;
            }
        }

        return Url.Action(nameof(ResetPassword), "Account", routeValues, Request.Scheme);
    }

    private void SetNoStoreHeaders()
    {
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    private static bool TryDecodeToken(string? encodedCode, out string decodedToken)
    {
        decodedToken = string.Empty;
        if (string.IsNullOrWhiteSpace(encodedCode))
        {
            return false;
        }

        try
        {
            var tokenBytes = WebEncoders.Base64UrlDecode(encodedCode);
            if (tokenBytes.Length == 0)
            {
                return false;
            }

            decodedToken = Encoding.UTF8.GetString(tokenBytes);
            return !string.IsNullOrWhiteSpace(decodedToken);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private string? SanitizePostedReturnUrl(string? returnUrl)
    {
        var sanitized = SanitizeReturnUrl(returnUrl);
        if (sanitized is null && !string.IsNullOrEmpty(returnUrl))
        {
            ModelState.Remove(nameof(LoginViewModel.ReturnUrl));
        }

        return sanitized;
    }

    private string? SanitizeReturnUrl(string? returnUrl)
    {
        return !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? returnUrl
            : null;
    }

    private IActionResult RedirectToLocal(string? returnUrl)
    {
        var safeUrl = SanitizeReturnUrl(returnUrl);
        if (safeUrl is not null)
        {
            return LocalRedirect(safeUrl);
        }

        return RedirectToAction("Index", "Notes");
    }
}
