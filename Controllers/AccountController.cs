using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ResultSheetGenerator.Entities;
using ResultSheetGenerator.Models;

namespace ResultSheetGenerator.Controllers;

/// <summary>Sign up, log in (password or Google) and log out.</summary>
[AllowAnonymous]
[Route("account")]
public class AccountController : Controller
{
    private const string GoogleScheme = "Google";

    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IAuthenticationSchemeProvider _schemes;
    private readonly ILogger<AccountController> _log;

    public AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        IAuthenticationSchemeProvider schemes, ILogger<AccountController> log)
    {
        _users = users;
        _signIn = signIn;
        _schemes = schemes;
        _log = log;
    }

    private IActionResult Back(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction("Sheets", "Home");

    // ------------------------------------------------------------------ log in

    [HttpGet("login")]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return Back(returnUrl);
        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var email = model.Email.Trim();
        var user = await _users.FindByEmailAsync(email);
        if (user == null)
        {
            ModelState.AddModelError("", "The email or password is not correct. Check them and try again, or create an account.");
            return View(model);
        }
        if (user.PasswordHash == null)
        {
            ModelState.AddModelError("", "This account was created with Google. Use the \"Continue with Google\" button to sign in.");
            return View(model);
        }

        var result = await _signIn.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            this.Toast("success", $"Welcome back, {FirstName(user)}.");
            return Back(model.ReturnUrl);
        }
        if (result.IsLockedOut)
        {
            _log.LogWarning("Locked out: {Email}", email);
            ModelState.AddModelError("", "Too many wrong passwords. This account is locked for 5 minutes. Try again then.");
            return View(model);
        }
        ModelState.AddModelError("", "The email or password is not correct. Check them and try again, or create an account.");
        return View(model);
    }

    // ------------------------------------------------------------------ sign up

    [HttpGet("register")]
    public IActionResult Register(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return Back(returnUrl);
        return View(new RegisterViewModel { ReturnUrl = returnUrl });
    }

    [HttpPost("register")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var email = model.Email.Trim();
        if (await _users.FindByEmailAsync(email) != null)
        {
            ModelState.AddModelError(nameof(model.Email), "An account with this email already exists. Log in instead.");
            return View(model);
        }

        var user = new ApplicationUser { UserName = email, Email = email, FullName = model.FullName.Trim() };
        var created = await _users.CreateAsync(user, model.Password);
        if (!created.Succeeded)
        {
            foreach (var error in created.Errors)
                ModelState.AddModelError(error.Code.Contains("Password") ? nameof(model.Password) : "", error.Description);
            return View(model);
        }

        await _signIn.SignInAsync(user, isPersistent: true);
        this.Toast("success", $"Account created. Welcome, {FirstName(user)}.");
        return Back(model.ReturnUrl);
    }

    // ------------------------------------------------------------------ Google

    [HttpPost("external-login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ExternalLogin(string? returnUrl = null)
    {
        if (await _schemes.GetSchemeAsync(GoogleScheme) == null)
        {
            this.Toast("error", "Google sign-in is not set up yet. Add Authentication:Google:ClientId and ClientSecret to the app settings (README, step 4), or use email and password.");
            return RedirectToAction(nameof(Login), new { returnUrl });
        }
        var redirect = Url.Action(nameof(ExternalCallback), "Account", new { returnUrl });
        var properties = _signIn.ConfigureExternalAuthenticationProperties(GoogleScheme, redirect);
        return Challenge(properties, GoogleScheme);
    }

    [HttpGet("external-callback")]
    public async Task<IActionResult> ExternalCallback(string? returnUrl = null, string? remoteError = null)
    {
        if (remoteError != null)
        {
            _log.LogWarning("Google sign-in failed: {Error}", remoteError);
            this.Toast("error", "Google sign-in did not complete: " + remoteError + ". Try again, or use email and password.");
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        var info = await _signIn.GetExternalLoginInfoAsync();
        if (info == null)
        {
            this.Toast("error", "Google sign-in expired before it finished. Click \"Continue with Google\" again.");
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        var signedIn = await _signIn.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: true, bypassTwoFactor: true);
        if (signedIn.Succeeded)
        {
            // Returning Google user: keep the profile picture current (people change it).
            var existing = await _users.FindByLoginAsync(info.LoginProvider, info.ProviderKey);
            if (existing != null && await SavePictureAsync(existing, info)) await _signIn.RefreshSignInAsync(existing);
            return Back(returnUrl);
        }
        if (signedIn.IsLockedOut)
        {
            this.Toast("error", "This account is locked for a few minutes after too many wrong passwords. Try again later.");
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        // First time with Google: create the account (or link to the account that already uses this email).
        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        if (string.IsNullOrWhiteSpace(email))
        {
            this.Toast("error", "Google did not share an email address, so an account could not be created. Use email and password instead.");
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        var user = await _users.FindByEmailAsync(email);
        if (user == null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = info.Principal.FindFirstValue(ClaimTypes.Name) ?? email
            };
            var created = await _users.CreateAsync(user);
            if (!created.Succeeded)
            {
                _log.LogError("Could not create Google user: {Errors}", string.Join("; ", created.Errors.Select(e => e.Description)));
                this.Toast("error", "Your account could not be created: " + string.Join(" ", created.Errors.Select(e => e.Description)));
                return RedirectToAction(nameof(Login), new { returnUrl });
            }
        }

        var linked = await _users.AddLoginAsync(user, info);
        if (!linked.Succeeded)
        {
            _log.LogError("Could not link Google login: {Errors}", string.Join("; ", linked.Errors.Select(e => e.Description)));
            this.Toast("error", "Your Google account could not be linked: " + string.Join(" ", linked.Errors.Select(e => e.Description)));
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        await SavePictureAsync(user, info);
        await _signIn.SignInAsync(user, isPersistent: true);
        this.Toast("success", $"Signed in with Google. Welcome, {FirstName(user)}.");
        return Back(returnUrl);
    }

    // ------------------------------------------------------------------ log out

    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signIn.SignOutAsync();
        this.Toast("info", "You are signed out.");
        return RedirectToAction("Index", "Home");
    }

    [HttpGet("denied")]
    public IActionResult Denied() => View();

    private static string FirstName(ApplicationUser u)
    {
        var name = string.IsNullOrWhiteSpace(u.FullName) ? (u.Email ?? "there") : u.FullName;
        return name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
    }

    /// <summary>
    /// Keeps Google's profile picture URL as a user claim named "picture" (no database column needed).
    /// Returns true when it changed, so the caller can refresh the sign-in cookie.
    /// </summary>
    private async Task<bool> SavePictureAsync(ApplicationUser user, ExternalLoginInfo info)
    {
        try
        {
            var url = info.Principal.FindFirstValue("urn:google:picture") ?? info.Principal.FindFirstValue("picture");
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
            var claims = await _users.GetClaimsAsync(user);
            var old = claims.FirstOrDefault(c => c.Type == "picture");
            if (old?.Value == url) return false;
            if (old != null) await _users.ReplaceClaimAsync(user, old, new Claim("picture", url));
            else await _users.AddClaimAsync(user, new Claim("picture", url));
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not save the Google profile picture");   // not worth failing the sign-in for
            return false;
        }
    }
}
