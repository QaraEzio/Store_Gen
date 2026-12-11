using System.ComponentModel.DataAnnotations;
using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace GrocerySaaS.SuperAdmin.Pages.Auth;

[AllowAnonymous]
[EnableRateLimiting("login")]
public sealed class LoginModel(
    SignInManager<User> signInManager,
    UserManager<User> userManager) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty(SupportsGet = true, Name = "inviteAccepted")]
    public string? InviteAccepted { get; set; }

    public string? StatusMessage => InviteAccepted == "1"
        ? "Your password is set. Sign in with the Super Admin account to manage the platform."
        : null;

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true && User.IsInRole(RoleNames.SuperAdmin))
            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();

        var user = await userManager.FindByEmailAsync(Input.Email.Trim());
        if (user is null || user.TenantId is not null || user.IsDeleted || !user.IsActive ||
            !await userManager.IsInRoleAsync(user, RoleNames.SuperAdmin))
        {
            ModelState.AddModelError(string.Empty, "Email or password was not recognized.");
            return Page();
        }

        var result = await signInManager.PasswordSignInAsync(user, Input.Password,
            Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");

        if (result.IsLockedOut)
            ModelState.AddModelError(string.Empty, "Too many unsuccessful attempts. Wait 15 minutes and try again.");
        else
            ModelState.AddModelError(string.Empty, "Email or password was not recognized.");
        return Page();
    }

    public sealed class InputModel
    {
        [Required, EmailAddress, StringLength(254)]
        public string Email { get; set; } = string.Empty;

        [Required, DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        public bool RememberMe { get; set; }
    }
}
