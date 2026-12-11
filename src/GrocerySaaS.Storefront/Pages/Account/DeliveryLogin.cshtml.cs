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
[EnableRateLimiting("customer-login")]
public sealed class DeliveryLoginModel(SignInManager<User> signInManager, UserManager<User> userManager,
    ITenantContext tenantContext) : PageModel
{
    [BindProperty] public InputModel Input { get; set; } = new();
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    public string StoreName => HttpContext.Items["StoreName"] as string ?? "Your market";

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true && User.IsInRole(RoleNames.DeliveryMan) &&
            Guid.TryParse(User.FindFirst("tenant_id")?.Value, out var ticketTenant) && ticketTenant == tenantContext.TenantId)
            return LocalRedirect(Url.IsLocalUrl(ReturnUrl) && ReturnUrl!.StartsWith("/delivery", StringComparison.Ordinal)
                ? ReturnUrl : "/delivery");
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();
        var user = await userManager.FindByEmailAsync(Input.Email.Trim());
        if (user is null || user.TenantId != tenantContext.TenantId || user.IsDeleted || !user.IsActive ||
            !await userManager.IsInRoleAsync(user, RoleNames.DeliveryMan))
        {
            ModelState.AddModelError(string.Empty, "Email or password was not recognized.");
            return Page();
        }
        var result = await signInManager.PasswordSignInAsync(user, Input.Password, Input.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            var target = Url.IsLocalUrl(ReturnUrl) && ReturnUrl!.StartsWith("/delivery", StringComparison.Ordinal)
                ? ReturnUrl : "/delivery";
            return LocalRedirect(target);
        }
        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "Too many unsuccessful attempts. Wait 15 minutes and try again."
            : "Email or password was not recognized.");
        return Page();
    }

    public sealed class InputModel
    {
        [Required, EmailAddress, StringLength(254)] public string Email { get; set; } = string.Empty;
        [Required, DataType(DataType.Password)] public string Password { get; set; } = string.Empty;
        public bool RememberMe { get; set; }
    }
}
