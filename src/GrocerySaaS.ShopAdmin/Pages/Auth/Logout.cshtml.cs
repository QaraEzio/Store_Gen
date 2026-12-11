using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GrocerySaaS.ShopAdmin.Pages.Auth;

public sealed class LogoutModel(SignInManager<GrocerySaaS.Domain.Users.User> signInManager) : PageModel
{
    public async Task<IActionResult> OnPostAsync()
    {
        await signInManager.SignOutAsync();
        return Redirect("/auth/login");
    }
}
