namespace GrocerySaaS.ShopAdmin.Services;

/// <summary>Per-circuit theme state lets store setting changes recolor the app shell immediately.</summary>
public sealed class StoreThemeState
{
    public StoreTheme? Current { get; private set; }
    public event Action? Changed;
    public void Set(StoreTheme theme) { Current = theme; Changed?.Invoke(); }
}
