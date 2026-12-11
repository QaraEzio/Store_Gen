using GrocerySaaS.Domain.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GrocerySaaS.SuperAdmin.Pages.Auth;

[Authorize(Policy = "PlatformSuperAdmin")]
public sealed class LogoutModel(SignInManager<User> signInManager) : PageModel
{
    public async Task<IActionResult> OnPostAsync()
    {
        await signInManager.SignOutAsync();
        return RedirectToPage("/Auth/Login");
    }
}
