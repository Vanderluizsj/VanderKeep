using System.Net;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VKeeper.Infraestrutura.Identity;
using VKeeper.Infraestrutura.Servicos;
using VKeeper.TestesIntegracao.Infraestrutura;

namespace VKeeper.TestesIntegracao.Web;

[Collection(IntegrationTestCollection.Name)]
public sealed class AccountIntegrationTests
{
    private readonly VKeeperWebApplicationFactory _factory;

    public AccountIntegrationTests(VKeeperWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GetChangePassword_WhenAnonymous_ShouldRedirectToLoginWithLocalReturnUrl()
    {
        using var client = CreateClientNoRedirect();

        var response = await client.GetAsync("/Account/ChangePassword");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        Assert.Contains("/Account/Login", response.Headers.Location!.OriginalString);
        Assert.Contains("ReturnUrl=%2FAccount%2FChangePassword", response.Headers.Location.OriginalString);
    }

    [Fact]
    public async Task Register_WithValidData_ShouldCreateVersion7UserSignInAndAllowProtectedAccess()
    {
        using var client = CreateClientNoRedirect();
        var email = CreateUniqueEmail();
        var displayName = "Maria Silva";

        var registerResponse = await RegisterUserAsync(client, displayName, email, "SenhaForte1");

        Assert.Equal(HttpStatusCode.Redirect, registerResponse.StatusCode);
        Assert.Equal("/Notes", registerResponse.Headers.Location?.OriginalString);

        var notesResponse = await client.GetAsync("/Notes");
        var notesHtml = await notesResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, notesResponse.StatusCode);
        Assert.Contains(displayName, notesHtml);
        Assert.Contains("Alterar senha", notesHtml);

        var changePasswordResponse = await client.GetAsync("/Account/ChangePassword");
        Assert.Equal(HttpStatusCode.OK, changePasswordResponse.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var createdUser = await userManager.FindByEmailAsync(email);
        Assert.NotNull(createdUser);
        Assert.Equal(7, createdUser.Id.Version);
        Assert.Equal(displayName, createdUser.DisplayName);
    }

    [Fact]
    public async Task Register_WithDuplicateEmail_ShouldReturnPortugueseValidationMessage()
    {
        var email = CreateUniqueEmail();
        using (var firstClient = CreateClientNoRedirect())
        {
            var firstResponse = await RegisterUserAsync(firstClient, "Primeiro", email, "SenhaForte1");
            Assert.Equal(HttpStatusCode.Redirect, firstResponse.StatusCode);
        }

        using var secondClient = CreateClientNoRedirect();
        var duplicateResponse = await RegisterUserAsync(secondClient, "Segundo", email, "SenhaForte1");
        var html = await duplicateResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, duplicateResponse.StatusCode);
        Assert.Contains("Já existe uma conta cadastrada com este e-mail.", html);
    }

    [Fact]
    public async Task Login_WithUnregisteredEmailOrWrongPassword_ShouldReturnSameGenericErrorMessage()
    {
        var existingEmail = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            await RegisterUserAsync(seedClient, "Usuario Teste", existingEmail, "SenhaForte1");
        }

        using var client1 = CreateClientNoRedirect();
        var unknownResponse = await LoginUserAsync(client1, CreateUniqueEmail(), "Qualquer1");
        var unknownHtml = await unknownResponse.Content.ReadAsStringAsync();

        using var client2 = CreateClientNoRedirect();
        var wrongPasswordResponse = await LoginUserAsync(client2, existingEmail, "SenhaErrada9");
        var wrongPasswordHtml = await wrongPasswordResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, unknownResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, wrongPasswordResponse.StatusCode);
        Assert.Contains("E-mail ou senha inválidos.", unknownHtml);
        Assert.Contains("E-mail ou senha inválidos.", wrongPasswordHtml);
    }

    [Fact]
    public async Task Register_WithWeakPassword_ShouldReturnPortuguesePolicyErrors()
    {
        using var client = CreateClientNoRedirect();
        var response = await RegisterUserAsync(client, "Usuario Fraco", CreateUniqueEmail(), "senhafraca");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("A senha deve conter pelo menos um número.", html);
        Assert.Contains("A senha deve conter pelo menos uma letra maiúscula.", html);
    }

    [Fact]
    public async Task Login_WithValidLocalReturnUrl_ShouldRedirectToRequestedLocalPath()
    {
        var email = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            await RegisterUserAsync(seedClient, "Usuario Local", email, "SenhaForte1");
        }

        using var loginClient = CreateClientNoRedirect();
        var response = await LoginUserAsync(loginClient, email, "SenhaForte1", returnUrl: "/Account/ChangePassword");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Account/ChangePassword", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("https://evil.example.com/phish")]
    [InlineData("//evil.example.com/phish")]
    public async Task Login_WithExternalOrProtocolRelativeReturnUrl_ShouldIgnoreAndRedirectLocally(string unsafeReturnUrl)
    {
        var email = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            await RegisterUserAsync(seedClient, "Usuario Seguro", email, "SenhaForte1");
        }

        using var loginClient = CreateClientNoRedirect();
        var response = await LoginUserAsync(loginClient, email, "SenhaForte1", returnUrl: unsafeReturnUrl);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Notes", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Login_ShouldEmitSecureHttpOnlyLaxAuthenticationCookie()
    {
        var email = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            await RegisterUserAsync(seedClient, "Usuario Cookie", email, "SenhaForte1");
        }

        using var loginClient = CreateClientNoRedirect();
        var response = await LoginUserAsync(loginClient, email, "SenhaForte1");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var setCookies));
        var authCookie = Assert.Single(setCookies, c => c.Contains(".AspNetCore.Identity.Application=", StringComparison.Ordinal));
        Assert.Contains("httponly", authCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", authCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", authCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Login_AfterFiveConsecutiveFailures_ShouldLockOutAccountAndRejectEvenCorrectPassword()
    {
        var email = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            await RegisterUserAsync(seedClient, "Usuario Lockout", email, "SenhaForte1");
        }

        using var client = CreateClientNoRedirect();
        HttpResponseMessage lastResponse = null!;
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            lastResponse = await LoginUserAsync(client, email, "SenhaErrada9");
        }

        var lockedHtml = await lastResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, lastResponse.StatusCode);
        Assert.Contains("Conta temporariamente bloqueada", lockedHtml);

        // Even with the right password, login must remain rejected while locked out.
        var correctPasswordWhileLocked = await LoginUserAsync(client, email, "SenhaForte1");
        var stillLockedHtml = await correctPasswordWhileLocked.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, correctPasswordWhileLocked.StatusCode);
        Assert.Contains("Conta temporariamente bloqueada", stillLockedHtml);
    }

    [Fact]
    public async Task Logout_WithoutAntiForgeryToken_ShouldReturnBadRequest()
    {
        using var client = CreateClientNoRedirect();
        await RegisterUserAsync(client, "Usuario CSRF", CreateUniqueEmail(), "SenhaForte1");

        using var emptyContent = new FormUrlEncodedContent(Array.Empty<KeyValuePair<string, string>>());
        var response = await client.PostAsync("/Account/Logout", emptyContent);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Logout_WithAntiForgeryToken_ShouldInvalidateSession()
    {
        using var client = CreateClientNoRedirect();
        await RegisterUserAsync(client, "Usuario Logout", CreateUniqueEmail(), "SenhaForte1");

        var notesHtml = await client.GetStringAsync("/Notes");
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(notesHtml);

        using var logoutForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token
        });

        var logoutResponse = await client.PostAsync("/Account/Logout", logoutForm);
        Assert.Equal(HttpStatusCode.Redirect, logoutResponse.StatusCode);

        var protectedResponse = await client.GetAsync("/Account/ChangePassword");
        Assert.Equal(HttpStatusCode.Redirect, protectedResponse.StatusCode);
        Assert.Contains("/Account/Login", protectedResponse.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ChangePassword_ShouldValidateCurrentPasswordAndAllowLoginWithNewPassword()
    {
        var email = CreateUniqueEmail();
        using var client = CreateClientNoRedirect();
        await RegisterUserAsync(client, "Usuario Senha", email, "SenhaAntiga1");

        // 1. Wrong current password must fail.
        var failedChange = await ChangePasswordAsync(client, "SenhaIncorreta9", "SenhaNova2");
        var failedHtml = await failedChange.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, failedChange.StatusCode);
        Assert.Contains("A senha atual informada está incorreta.", failedHtml);

        // 2. Valid current password must succeed and preserve authenticated session.
        var successChange = await ChangePasswordAsync(client, "SenhaAntiga1", "SenhaNova2");
        Assert.Equal(HttpStatusCode.Redirect, successChange.StatusCode);
        Assert.Equal("/Account/ChangePassword", successChange.Headers.Location?.OriginalString);

        var afterChangePage = await client.GetAsync("/Account/ChangePassword");
        var afterChangeHtml = await afterChangePage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, afterChangePage.StatusCode);
        Assert.Contains("Senha alterada com sucesso.", afterChangeHtml);

        // 3. New login must reject old password and accept new password.
        using var freshClient = CreateClientNoRedirect();
        var oldLogin = await LoginUserAsync(freshClient, email, "SenhaAntiga1");
        Assert.Equal(HttpStatusCode.OK, oldLogin.StatusCode);

        var newLogin = await LoginUserAsync(freshClient, email, "SenhaNova2");
        Assert.Equal(HttpStatusCode.Redirect, newLogin.StatusCode);
    }

    [Fact]
    public async Task LoginPage_ShouldDisplayForgotPasswordLink()
    {
        using var client = CreateClientNoRedirect();

        var response = await client.GetAsync("/Account/Login");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/Account/ForgotPassword", html);
        Assert.Contains("data-vkeeper-forgot-link", html);
        Assert.Contains("Esqueci minha senha", html);

        var forgotResponse = await client.GetAsync("/Account/ForgotPassword");
        var forgotHtml = await forgotResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, forgotResponse.StatusCode);
        Assert.Contains("data-vkeeper-forgot-email", forgotHtml);
        Assert.Contains("prefilledEmailNotice", forgotHtml);
    }

    [Fact]
    public async Task ForgotPassword_WithoutAntiForgeryToken_ShouldReturnBadRequest()
    {
        using var client = CreateClientNoRedirect();
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = CreateUniqueEmail()
        });

        var response = await client.PostAsync("/Account/ForgotPassword", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ForgotPassword_WithUnregisteredEmail_ShouldRedirectToConfirmationWithoutSendingEmail()
    {
        using var client = CreateClientNoRedirect();
        var unknownEmail = CreateUniqueEmail();

        var response = await RequestPasswordResetAsync(client, unknownEmail);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Account/ForgotPasswordConfirmation", response.Headers.Location?.OriginalString);
        Assert.Null(_factory.EmailService.GetLatestFor(unknownEmail));

        var confirmationResponse = await client.GetAsync("/Account/ForgotPasswordConfirmation");
        var confirmationHtml = await confirmationResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, confirmationResponse.StatusCode);
        Assert.Contains("Se existir uma conta cadastrada com o e-mail", confirmationHtml);
        Assert.Contains("tes*****@vkeeper.local", confirmationHtml);
        Assert.DoesNotContain(unknownEmail, confirmationHtml);

        // Direct GET without TempData falls back to the generic neutral text.
        using var directClient = CreateClientNoRedirect();
        var directConfirmation = await directClient.GetAsync("/Account/ForgotPasswordConfirmation");
        var directHtml = await directConfirmation.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, directConfirmation.StatusCode);
        Assert.Contains("Se existir uma conta cadastrada com o e-mail informado", directHtml);
    }

    [Fact]
    public async Task ResetPassword_WithMissingOrMalformedParameters_ShouldRedirectToForgotPassword()
    {
        using var client = CreateClientNoRedirect();

        var missingParamsResponse = await client.GetAsync("/Account/ResetPassword");
        Assert.Equal(HttpStatusCode.Redirect, missingParamsResponse.StatusCode);
        Assert.Equal("/Account/ForgotPassword", missingParamsResponse.Headers.Location?.OriginalString);

        var malformedResponse = await client.GetAsync("/Account/ResetPassword?userId=not-a-guid&code=%%%");
        Assert.Equal(HttpStatusCode.Redirect, malformedResponse.StatusCode);
        Assert.Equal("/Account/ForgotPassword", malformedResponse.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ForgotPasswordAndResetPassword_EndToEnd_ShouldReplacePasswordClearLockoutAndInvalidateToken()
    {
        var email = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            var registerResponse = await RegisterUserAsync(seedClient, "Usuario Recuperacao", email, "SenhaAntiga1");
            Assert.Equal(HttpStatusCode.Redirect, registerResponse.StatusCode);
        }

        // Trigger lockout to ensure password reset clears active lockout too.
        using (var lockClient = CreateClientNoRedirect())
        {
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                await LoginUserAsync(lockClient, email, "SenhaErrada9");
            }
        }

        // 1. Request password reset link.
        using var resetClient = CreateClientNoRedirect();
        var forgotResponse = await RequestPasswordResetAsync(resetClient, email);
        Assert.Equal(HttpStatusCode.Redirect, forgotResponse.StatusCode);
        Assert.Equal("/Account/ForgotPasswordConfirmation", forgotResponse.Headers.Location?.OriginalString);

        var sentEmail = _factory.EmailService.GetLatestFor(email);
        Assert.NotNull(sentEmail);
        Assert.Equal("Usuario Recuperacao", sentEmail.RecipientName);
        Assert.DoesNotContain(email, sentEmail.ResetUrl, StringComparison.OrdinalIgnoreCase);

        var resetUri = new Uri(sentEmail.ResetUrl);
        Assert.Equal("/Account/ResetPassword", resetUri.AbsolutePath);

        // 2. Open reset page and verify no-store cache headers and no-referrer policy.
        var resetGetResponse = await resetClient.GetAsync(resetUri.PathAndQuery);
        var resetGetHtml = await resetGetResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, resetGetResponse.StatusCode);
        Assert.True(resetGetResponse.Headers.CacheControl?.NoStore == true);
        Assert.True(resetGetResponse.Headers.TryGetValues("Referrer-Policy", out var referrerPolicies));
        Assert.Contains("no-referrer", referrerPolicies);
        Assert.Contains("Criar nova senha", resetGetHtml);

        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(resetUri.Query);
        var userId = query["userId"].ToString();
        var code = query["code"].ToString();

        // 3. Reject weak password on reset.
        var weakResetResponse = await SubmitResetPasswordAsync(resetClient, userId, code, "fraca");
        var weakResetHtml = await weakResetResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, weakResetResponse.StatusCode);
        Assert.Contains("A nova senha deve ter entre", weakResetHtml);

        // 4. Apply valid new password.
        var validResetResponse = await SubmitResetPasswordAsync(resetClient, userId, code, "NovaSenhaForte2");
        Assert.Equal(HttpStatusCode.Redirect, validResetResponse.StatusCode);
        Assert.Equal("/Account/Login", validResetResponse.Headers.Location?.OriginalString);

        var loginAfterReset = await resetClient.GetAsync("/Account/Login");
        var loginAfterResetHtml = await loginAfterReset.Content.ReadAsStringAsync();
        Assert.Contains("Senha redefinida com sucesso!", loginAfterResetHtml);

        // 5. Old password fails and new password succeeds immediately (lockout cleared).
        using var authClient = CreateClientNoRedirect();
        var oldPasswordLogin = await LoginUserAsync(authClient, email, "SenhaAntiga1");
        Assert.Equal(HttpStatusCode.OK, oldPasswordLogin.StatusCode);

        var newPasswordLogin = await LoginUserAsync(authClient, email, "NovaSenhaForte2");
        Assert.Equal(HttpStatusCode.Redirect, newPasswordLogin.StatusCode);
        Assert.Equal("/Notes", newPasswordLogin.Headers.Location?.OriginalString);

        // 6. Reusing the same reset token must be rejected.
        using var replayClient = CreateClientNoRedirect();
        var replayResponse = await SubmitResetPasswordAsync(replayClient, userId, code, "OutraSenhaForte3");
        var replayHtml = await replayResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, replayResponse.StatusCode);
        Assert.Contains("Este link de redefinição é inválido ou expirou.", replayHtml);
    }

    [Fact]
    public async Task ResetPassword_WithoutAntiForgeryToken_ShouldReturnBadRequest()
    {
        using var client = CreateClientNoRedirect();
        var validCode = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes("fake-token"));

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserId"] = Guid.CreateVersion7().ToString("D"),
            ["Code"] = validCode,
            ["NewPassword"] = "NovaSenhaForte2",
            ["ConfirmNewPassword"] = "NovaSenhaForte2"
        });

        var response = await client.PostAsync("/Account/ResetPassword", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ResetPassword_WithInvalidTokenOrNonExistentUserOrEmptyHiddenFields_ShouldPreserveLockoutAndShowSameError()
    {
        var email = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            var registerResponse = await RegisterUserAsync(seedClient, "Usuario Bloqueado", email, "SenhaForte1");
            Assert.Equal(HttpStatusCode.Redirect, registerResponse.StatusCode);
        }

        Guid userId;
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByEmailAsync(email);
            Assert.NotNull(user);
            userId = user.Id;
        }

        using (var lockClient = CreateClientNoRedirect())
        {
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                await LoginUserAsync(lockClient, email, "SenhaErrada9");
            }
        }

        var invalidEncodedCode = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes("invalid-reset-token"));

        // 1. Existing locked user with invalid token must fail AND remain locked out.
        using var client = CreateClientNoRedirect();
        var invalidTokenResponse = await SubmitResetPasswordAsync(client, userId.ToString("D"), invalidEncodedCode, "NovaSenhaForte2");
        var invalidTokenHtml = await invalidTokenResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, invalidTokenResponse.StatusCode);
        Assert.Contains("Este link de redefinição é inválido ou expirou. Solicite um novo link.", invalidTokenHtml);
        Assert.Contains("Solicitar um novo link de redefinição", invalidTokenHtml);

        using (var verifyLockClient = CreateClientNoRedirect())
        {
            var lockedLogin = await LoginUserAsync(verifyLockClient, email, "SenhaForte1");
            var lockedHtml = await lockedLogin.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, lockedLogin.StatusCode);
            Assert.Contains("Conta temporariamente bloqueada", lockedHtml);
        }

        // 2. Non-existent user id with syntactically valid token must return the exact same error message.
        var unknownUserResponse = await SubmitResetPasswordAsync(client, Guid.CreateVersion7().ToString("D"), invalidEncodedCode, "NovaSenhaForte2");
        var unknownUserHtml = await unknownUserResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, unknownUserResponse.StatusCode);
        Assert.Contains("Este link de redefinição é inválido ou expirou. Solicite um novo link.", unknownUserHtml);

        // 3. Tampered empty hidden fields must show the visible error instead of failing silently.
        var getValidPage = await client.GetAsync($"/Account/ResetPassword?userId={userId:D}&code={Uri.EscapeDataString(invalidEncodedCode)}");
        var csrfToken = AntiForgeryHelper.ExtractRequestVerificationToken(await getValidPage.Content.ReadAsStringAsync());

        using var emptyHiddenForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = csrfToken,
            ["UserId"] = string.Empty,
            ["Code"] = string.Empty,
            ["NewPassword"] = "NovaSenhaForte2",
            ["ConfirmNewPassword"] = "NovaSenhaForte2"
        });

        var emptyHiddenResponse = await client.PostAsync("/Account/ResetPassword", emptyHiddenForm);
        var emptyHiddenHtml = await emptyHiddenResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, emptyHiddenResponse.StatusCode);
        Assert.Contains("Este link de redefinição é inválido ou expirou. Solicite um novo link.", emptyHiddenHtml);
        Assert.Contains("Solicitar um novo link de redefinição", emptyHiddenHtml);
    }

    [Fact]
    public async Task ForgotPassword_WhenEmailServiceThrows_ShouldStillRedirectNeutrallyWithoutServerError()
    {
        var email = CreateUniqueEmail();
        using (var seedClient = CreateClientNoRedirect())
        {
            var registerResponse = await RegisterUserAsync(seedClient, "Usuario Falha Smtp", email, "SenhaForte1");
            Assert.Equal(HttpStatusCode.Redirect, registerResponse.StatusCode);
        }

        _factory.EmailService.FailNextSendWith(new InvalidOperationException("Simulated SMTP outage."));

        using var client = CreateClientNoRedirect();
        var response = await RequestPasswordResetAsync(client, email);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/Account/ForgotPasswordConfirmation", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public void SecurityOptions_ShouldConfigureOneHourTokenLifespanAndDisableEmailFallbackOutsideDevelopment()
    {
        using var scope = _factory.Services.CreateScope();
        var tokenOptions = scope.ServiceProvider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value;
        var deliveryOptions = scope.ServiceProvider.GetRequiredService<IOptions<EmailDeliveryOptions>>().Value;

        Assert.Equal(TimeSpan.FromHours(1), tokenOptions.TokenLifespan);
        Assert.False(deliveryOptions.AllowDevelopmentLogFallback);
    }

    [Fact]
    public async Task AccessDenied_ShouldRedirectToForbiddenErrorPage()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = true
        });

        var response = await client.GetAsync("/Account/AccessDenied");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("Acesso negado", html);
    }

    private HttpClient CreateClientNoRedirect()
    {
        return _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
    }

    private static string CreateUniqueEmail() => $"teste-{Guid.NewGuid():N}@vkeeper.local";

    private static async Task<HttpResponseMessage> RegisterUserAsync(
        HttpClient client,
        string displayName,
        string email,
        string password,
        string? returnUrl = null)
    {
        var getUrl = string.IsNullOrWhiteSpace(returnUrl)
            ? "/Account/Register"
            : $"/Account/Register?returnUrl={Uri.EscapeDataString(returnUrl)}";

        var getResponse = await client.GetAsync(getUrl);
        var getHtml = await getResponse.Content.ReadAsStringAsync();
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(getHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["DisplayName"] = displayName,
            ["Email"] = email,
            ["Password"] = password,
            ["ConfirmPassword"] = password,
            ["ReturnUrl"] = returnUrl ?? string.Empty
        });

        return await client.PostAsync("/Account/Register", form);
    }

    private static async Task<HttpResponseMessage> LoginUserAsync(
        HttpClient client,
        string email,
        string password,
        string? returnUrl = null)
    {
        var getUrl = string.IsNullOrWhiteSpace(returnUrl)
            ? "/Account/Login"
            : $"/Account/Login?returnUrl={Uri.EscapeDataString(returnUrl)}";

        var getResponse = await client.GetAsync(getUrl);
        var getHtml = await getResponse.Content.ReadAsStringAsync();
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(getHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Email"] = email,
            ["Password"] = password,
            ["RememberMe"] = "false",
            ["ReturnUrl"] = returnUrl ?? string.Empty
        });

        return await client.PostAsync("/Account/Login", form);
    }

    private static async Task<HttpResponseMessage> ChangePasswordAsync(
        HttpClient client,
        string currentPassword,
        string newPassword)
    {
        var getResponse = await client.GetAsync("/Account/ChangePassword");
        var getHtml = await getResponse.Content.ReadAsStringAsync();
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(getHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["CurrentPassword"] = currentPassword,
            ["NewPassword"] = newPassword,
            ["ConfirmNewPassword"] = newPassword
        });

        return await client.PostAsync("/Account/ChangePassword", form);
    }

    private static async Task<HttpResponseMessage> RequestPasswordResetAsync(
        HttpClient client,
        string email)
    {
        var getResponse = await client.GetAsync("/Account/ForgotPassword");
        var getHtml = await getResponse.Content.ReadAsStringAsync();
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(getHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Email"] = email
        });

        return await client.PostAsync("/Account/ForgotPassword", form);
    }

    private static async Task<HttpResponseMessage> SubmitResetPasswordAsync(
        HttpClient client,
        string userId,
        string code,
        string newPassword)
    {
        var getUrl = $"/Account/ResetPassword?userId={Uri.EscapeDataString(userId)}&code={Uri.EscapeDataString(code)}";
        var getResponse = await client.GetAsync(getUrl);
        var getHtml = await getResponse.Content.ReadAsStringAsync();
        var token = AntiForgeryHelper.ExtractRequestVerificationToken(getHtml);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["UserId"] = userId,
            ["Code"] = code,
            ["NewPassword"] = newPassword,
            ["ConfirmNewPassword"] = newPassword
        });

        return await client.PostAsync("/Account/ResetPassword", form);
    }
}
