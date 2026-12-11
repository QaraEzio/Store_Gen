using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using GrocerySaaS.SuperAdmin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace GrocerySaaS.SuperAdmin.Pages.Invites;

[AllowAnonymous]
[EnableRateLimiting("invite-accept")]
public sealed class AcceptModel(InviteAcceptanceService acceptanceService, IConfiguration configuration) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Token { get; set; }

    [BindProperty(SupportsGet = true, Name = "accepted")]
    public string? Accepted { get; set; }

    [BindProperty(SupportsGet = true, Name = "shop")]
    public string? ShopSubdomain { get; set; }

    public string? ShopAdminLoginUrl { get; private set; }

    [BindProperty]
    public AcceptInput Input { get; set; } = new();

    public InvitationPreview? Preview { get; private set; }
    public bool InviteAccepted => Accepted == "1";
    public string ErrorMessage { get; private set; } = "The invitation is expired, was cancelled, or has already been accepted.";

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        if (InviteAccepted)
        {
            var subdomain = ShopSubdomain?.Trim().ToLowerInvariant();
            if (subdomain is not null && Regex.IsMatch(subdomain, "^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$"))
            {
                var template = configuration["ShopAdmin:PublicBaseUrl"] ?? "http://{subdomain}.localhost:8082";
                var candidate = template.Replace("{subdomain}", subdomain, StringComparison.OrdinalIgnoreCase).TrimEnd('/');
                if (Uri.TryCreate(candidate, UriKind.Absolute, out var loginUri) && loginUri.Scheme is "http" or "https")
                    ShopAdminLoginUrl = candidate + "/auth/login";
            }
            return;
        }
        Preview = await acceptanceService.GetPreviewAsync(Token, cancellationToken);
        Input.Token = Token ?? string.Empty;
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        Token = Input.Token;
        if (!ModelState.IsValid)
        {
            Preview = await acceptanceService.GetPreviewAsync(Token, cancellationToken);
            return Page();
        }

        try
        {
            Preview = await acceptanceService.GetPreviewAsync(Input.Token, cancellationToken);
            await acceptanceService.AcceptAsync(Input.Token, Input.Password, cancellationToken);
            return RedirectToPage("/Invites/Accept", new { accepted = "1", shop = Preview?.TenantSubdomain });
        }
        catch (InvalidOperationException ex)
        {
            ErrorMessage = ex.Message;
            Preview = await acceptanceService.GetPreviewAsync(Token, cancellationToken);
            return Page();
        }
    }

    public sealed class AcceptInput
    {
        [Required]
        public string Token { get; set; } = string.Empty;

        [Required, StringLength(128, MinimumLength = 12), DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required, Compare(nameof(Password)), DataType(DataType.Password)]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
