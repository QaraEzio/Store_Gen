namespace GrocerySaaS.Storefront;

public sealed class StorefrontUiState
{
    public event Action? CartChanged;
    public void NotifyCartChanged() => CartChanged?.Invoke();
}
