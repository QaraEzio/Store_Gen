using System.ComponentModel.DataAnnotations;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace GrocerySaaS.Storefront.Pages.Account;

[AllowAnonymous]
[EnableRateLimiting("customer-register")]
public sealed class RegisterModel(UserManager<User> userManager, SignInManager<User> signInManager,
    ITenantContext tenantContext) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string StoreName => HttpContext.Items["StoreName"] as string ?? "Your market";

    public IActionResult OnGet() => Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        if (tenantContext.TenantId is null)
        {
            ModelState.AddModelError(string.Empty, "Store context could not be resolved.");
            return Page();
        }
        var email = Input.Email.Trim();
        var user = new User
        {
            UserName = email,
            Email = email,
            DisplayName = Input.DisplayName.Trim(),
            EmailConfirmed = false,
            IsActive = true
        };
        var result = await userManager.CreateAsync(user, Input.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError(string.Empty, error.Code == "DuplicateUserName"
                    ? "An account with this email already exists for this store."
                    : error.Description);
            return Page();
        }
        if (!await userManager.IsInRoleAsync(user, RoleNames.Customer))
        {
            var roleResult = await userManager.AddToRoleAsync(user, RoleNames.Customer);
            if (!roleResult.Succeeded)
            {
                await userManager.DeleteAsync(user);
                ModelState.AddModelError(string.Empty, "Customer registration is temporarily unavailable.");
                return Page();
            }
        }
        await signInManager.SignInAsync(user, isPersistent: false);
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl! : "/");
    }

    public sealed class InputModel
    {
        [Required, StringLength(160, MinimumLength = 2)] public string DisplayName { get; set; } = string.Empty;
        [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = string.Empty;
        [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 12)]
        public string Password { get; set; } = string.Empty;
        [Required, DataType(DataType.Password), Compare(nameof(Password))]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
