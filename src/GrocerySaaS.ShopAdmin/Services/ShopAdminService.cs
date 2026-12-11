using System.Data;
using System.Net.Mail;
using GrocerySaaS.Application.Tenancy;
using GrocerySaaS.Domain.Catalog;
using GrocerySaaS.Domain.Inventory;
using GrocerySaaS.Domain.Plans;
using GrocerySaaS.Domain.Products;
using GrocerySaaS.Domain.Tenants;
using GrocerySaaS.Infrastructure.Persistence;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.EntityFrameworkCore;

namespace GrocerySaaS.ShopAdmin.Services;

/// <summary>Tenant-scoped catalog, inventory and settings operations. EF filters and write guards are the second boundary.</summary>
public sealed class ShopAdminService(IDbContextFactory<GroceryDbContext> contextFactory,
    ITenantContext tenantContext, StoreImageStorage images)
{
    private Guid TenantId => tenantContext.TenantId
        ?? throw new InvalidOperationException("No active store was resolved for this request.");

    public async Task<StoreTheme> GetThemeAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await (from tenant in db.Tenants.AsNoTracking()
                      join plan in db.Plans.AsNoTracking() on tenant.PlanId equals plan.Id
                      where tenant.Id == TenantId && tenant.IsActive
                      select new StoreTheme(tenant.Name, tenant.Subdomain, tenant.PrimaryColor, tenant.SecondaryColor,
                          tenant.Currency, tenant.LogoPath, tenant.ContactEmail, tenant.ContactPhone, plan.MaxProducts, plan.MaxDeliveryMen))
            .SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("This store is unavailable.");
    }

    public async Task<ShopDashboard> GetDashboardAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var tenant = await db.Tenants.AsNoTracking().Where(t => t.Id == TenantId && t.IsActive)
            .Select(t => new { t.Name, t.Currency, t.PlanId }).SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("This store is unavailable.");
        var plan = await db.Plans.AsNoTracking().Where(p => p.Id == tenant.PlanId)
            .Select(p => new { p.Name, p.MaxProducts }).SingleAsync(ct);
        var products = db.Products.AsNoTracking();
        return new ShopDashboard(await products.CountAsync(ct), await db.Categories.CountAsync(ct),
            await products.CountAsync(p => p.StockQuantity > 0 && p.StockQuantity <= p.LowStockThreshold, ct),
            await products.CountAsync(p => p.StockQuantity == 0, ct), plan.MaxProducts, plan.Name, tenant.Currency);
    }

    public async Task<IReadOnlyList<CategoryRow>> GetCategoriesAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var categories = await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.ParentCategoryId, ParentName = c.ParentCategory == null ? null : c.ParentCategory.Name,
                c.ImagePath, c.SortOrder, c.IsActive })
            .ToListAsync(ct);
        var productCounts = await db.Products.AsNoTracking().Where(p => p.CategoryId != null)
            .GroupBy(p => p.CategoryId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync(ct);
        var counts = productCounts.ToDictionary(x => x.Id, x => x.Count);
        return categories.Select(c => new CategoryRow(c.Id, c.Name, c.ParentCategoryId, c.ParentName, c.ImagePath,
            c.SortOrder, c.IsActive, counts.GetValueOrDefault(c.Id))).ToArray();
    }

    public async Task<CategoryDraft> GetCategoryDraftAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Categories.AsNoTracking().Where(c => c.Id == id)
            .Select(c => new CategoryDraft { Id = c.Id, Name = c.Name, Description = c.Description,
                ParentCategoryId = c.ParentCategoryId, SortOrder = c.SortOrder, IsActive = c.IsActive })
            .SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Category not found.");
    }

    public async Task<IReadOnlyList<SelectOption>> GetCategoryOptionsAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Categories.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new SelectOption(c.Id, c.ParentCategoryId == null ? c.Name : c.ParentCategory!.Name + " / " + c.Name))
            .ToListAsync(ct);
    }

    public async Task<Guid> SaveCategoryAsync(CategoryDraft draft, IBrowserFile? imageFile, CancellationToken ct = default)
    {
        var name = draft.Name.Trim();
        if (name.Length is < 2 or > 120) throw new InvalidOperationException("Category names must contain 2–120 characters.");
        if ((draft.Description?.Length ?? 0) > 500) throw new InvalidOperationException("Category descriptions cannot exceed 500 characters.");
        if (draft.SortOrder < 0) throw new InvalidOperationException("Sort order cannot be negative.");
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        Category? category = null;
        if (draft.Id is Guid id)
            category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id, ct)
                ?? throw new KeyNotFoundException("Category not found.");
        if (draft.ParentCategoryId == draft.Id && draft.Id is not null)
            throw new InvalidOperationException("A category cannot be its own parent.");
        if (draft.ParentCategoryId is Guid parentId)
        {
            var parent = await db.Categories.SingleOrDefaultAsync(c => c.Id == parentId && c.IsActive, ct)
                ?? throw new InvalidOperationException("Choose an active parent category from this store.");
            if (parent.ParentCategoryId is not null)
                throw new InvalidOperationException("Sub-categories can only be one level deep.");
            if (category is not null && await db.Categories.AnyAsync(c => c.ParentCategoryId == category.Id, ct))
                throw new InvalidOperationException("A category with sub-categories must remain a top-level category.");
        }
        if (await db.Categories.AnyAsync(c => c.Id != draft.Id && c.ParentCategoryId == draft.ParentCategoryId &&
                c.Name.ToLower() == name.ToLower(), ct))
            throw new InvalidOperationException("A category with this name already exists at the selected level.");

        string? newImagePath = null;
        if (imageFile is not null) newImagePath = await images.SaveAsync(TenantId, "categories", imageFile, ct);
        if (category is null)
        {
            category = new Category();
            db.Categories.Add(category);
        }
        var oldImagePath = category.ImagePath;
        category.Name = name;
        category.Description = draft.Description?.Trim();
        category.ParentCategoryId = draft.ParentCategoryId;
        category.SortOrder = draft.SortOrder;
        category.IsActive = draft.IsActive;
        if (newImagePath is not null) category.ImagePath = newImagePath;
        try { await db.SaveChangesAsync(ct); }
        catch
        {
            if (newImagePath is not null) images.Delete(newImagePath);
            throw;
        }
        if (newImagePath is not null) images.Delete(oldImagePath);
        return category.Id;
    }

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new KeyNotFoundException("Category not found.");
        if (await db.Categories.AnyAsync(c => c.ParentCategoryId == id, ct))
            throw new InvalidOperationException("Move or delete this category’s sub-categories first.");
        if (await db.Products.AnyAsync(p => p.CategoryId == id, ct))
            throw new InvalidOperationException("Reassign or remove the category’s products first.");
        db.Categories.Remove(category);
        await db.SaveChangesAsync(ct);
        images.Delete(category.ImagePath);
    }

    public async Task<IReadOnlyList<ProductRow>> GetProductsAsync(string? search = null, Guid? categoryId = null,
        CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Sku.ToLower().Contains(term));
        }
        if (categoryId is Guid id) query = query.Where(p => p.CategoryId == id);
        var products = await query.OrderBy(p => p.Name).Select(p => new
        {
            p.Id, p.Name, p.Sku, CategoryName = p.Category == null ? "Uncategorized" :
                p.Category.ParentCategory == null ? p.Category.Name : p.Category.ParentCategory.Name + " / " + p.Category.Name,
            p.Price, p.DiscountPrice, p.Unit, p.StockQuantity, p.LowStockThreshold,
            ImagePath = p.Images.OrderBy(i => i.SortOrder).Select(i => i.ImagePath).FirstOrDefault(),
            ImageCount = p.Images.Count
        }).ToListAsync(ct);
        return products.Select(p => new ProductRow(p.Id, p.Name, p.Sku, p.CategoryName, p.ImagePath, p.Price,
            p.DiscountPrice, p.Unit, p.StockQuantity, p.LowStockThreshold, p.ImageCount)).ToArray();
    }

    public async Task<ProductDraft> GetProductDraftAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Products.AsNoTracking().Where(p => p.Id == id)
            .Select(p => new ProductDraft { Id = p.Id, Name = p.Name, Description = p.Description, Sku = p.Sku,
                CategoryId = p.CategoryId, Price = p.Price, DiscountPrice = p.DiscountPrice, Unit = p.Unit,
                LowStockThreshold = p.LowStockThreshold })
            .SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Product not found.");
    }

    public async Task<IReadOnlyList<ProductImageRow>> GetProductImagesAsync(Guid productId,
        CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        if (!await db.Products.AnyAsync(p => p.Id == productId, ct)) throw new KeyNotFoundException("Product not found.");
        return await db.ProductImages.AsNoTracking().Where(i => i.ProductId == productId)
            .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder)
            .Select(i => new ProductImageRow(i.Id, i.ImagePath, i.IsPrimary)).ToListAsync(ct);
    }

    public async Task<Guid> SaveProductAsync(ProductDraft draft, IReadOnlyList<IBrowserFile> uploadFiles,
        IReadOnlyCollection<Guid>? removeImageIds = null, Guid? actorId = null, CancellationToken ct = default)
    {
        var name = draft.Name.Trim();
        var sku = draft.Sku.Trim();
        var unit = draft.Unit.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || string.IsNullOrWhiteSpace(sku) || sku.Length > 80 ||
            string.IsNullOrWhiteSpace(unit) || unit.Length > 32)
            throw new InvalidOperationException("Product name (up to 200 characters), SKU (up to 80), and unit (up to 32) are required.");
        if (draft.Description.Length > 4000) throw new InvalidOperationException("Product descriptions cannot exceed 4,000 characters.");
        if (draft.Price is <= 0 or > 10_000_000 || draft.DiscountPrice is <= 0 or > 10_000_000 || draft.DiscountPrice >= draft.Price)
            throw new InvalidOperationException("Price must be positive; a discount must be positive and lower than the regular price.");
        if (draft.LowStockThreshold is < 0 or > 1_000_000 || draft.InitialStock is < 0 or > 1_000_000)
            throw new InvalidOperationException("Stock values must be between zero and one million.");
        if (uploadFiles.Count > 8) throw new InvalidOperationException("Upload no more than 8 images at a time.");
        var tenantId = TenantId;
        var savedPaths = new List<string>();
        var removedPaths = new List<string>();
        try
        {
            foreach (var file in uploadFiles) savedPaths.Add(await images.SaveAsync(tenantId, "products", file, ct));
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            Product? product = null;
            if (draft.Id is Guid id)
                product = await db.Products.Include(p => p.Images).SingleOrDefaultAsync(p => p.Id == id, ct)
                    ?? throw new KeyNotFoundException("Product not found.");
            else
            {
                var limits = await (from t in db.Tenants join p in db.Plans on t.PlanId equals p.Id
                                    where t.Id == tenantId && t.IsActive
                                    select new { p.MaxProducts }).SingleOrDefaultAsync(ct)
                    ?? throw new InvalidOperationException("The store plan could not be loaded.");
                var currentCount = await db.Products.CountAsync(ct);
                if (currentCount >= limits.MaxProducts)
                    throw new InvalidOperationException($"Your plan allows up to {limits.MaxProducts} active products. Upgrade your plan to add more.");
                product = new Product();
                db.Products.Add(product);
            }

            if (draft.CategoryId is Guid categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId && c.IsActive, ct))
                throw new InvalidOperationException("Choose a category from this store.");
            if (await db.Products.AnyAsync(p => p.Id != product.Id && p.Sku.ToLower() == sku.ToLower(), ct))
                throw new InvalidOperationException("That SKU is already in use in this store.");

            product.Name = name;
            product.Description = draft.Description.Trim();
            product.Sku = sku;
            product.CategoryId = draft.CategoryId;
            product.Price = draft.Price;
            product.DiscountPrice = draft.DiscountPrice;
            product.Unit = unit;
            product.LowStockThreshold = draft.LowStockThreshold;

            var removals = removeImageIds?.ToHashSet() ?? [];
            foreach (var image in product.Images.Where(i => removals.Contains(i.Id)).ToArray())
            {
                db.ProductImages.Remove(image);
                removedPaths.Add(image.ImagePath);
            }
            var remaining = product.Images.Count(i => !removals.Contains(i.Id));
            if (remaining + savedPaths.Count > 8)
                throw new InvalidOperationException("A product can have at most 8 images.");
            var order = remaining;
            foreach (var path in savedPaths)
            {
                product.Images.Add(new ProductImage { ImagePath = path, SortOrder = order++, IsPrimary = remaining == 0 && order == 1 });
            }
            if (!product.Images.Any(i => i.IsPrimary && !removals.Contains(i.Id)))
            {
                var first = product.Images.FirstOrDefault(i => !removals.Contains(i.Id));
                if (first is not null) first.IsPrimary = true;
            }

            if (draft.Id is null && draft.InitialStock > 0)
            {
                product.StockQuantity = draft.InitialStock;
                product.InventoryMovements.Add(new InventoryMovement
                {
                    Type = InventoryMovementType.Opening, QuantityBefore = 0, QuantityChange = draft.InitialStock,
                    QuantityAfter = draft.InitialStock, Note = "Opening stock", CreatedByUserId = actorId
                });
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            foreach (var path in removedPaths) images.Delete(path);
            return product.Id;
        }
        catch
        {
            foreach (var path in savedPaths) images.Delete(path);
            throw;
        }
    }

    public async Task DeleteProductAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var product = await db.Products.Include(p => p.Images).SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new KeyNotFoundException("Product not found.");
        db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
        foreach (var image in product.Images) images.Delete(image.ImagePath);
    }

    public async Task<IReadOnlyList<InventoryRow>> GetInventoryMovementsAsync(string? search = null,
        CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        var query = db.InventoryMovements.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(m => m.Product.Name.ToLower().Contains(term) || m.Product.Sku.ToLower().Contains(term));
        }
        var projection = query.Select(m => new InventoryRow(m.Id, m.Product.Name, m.Product.Sku, m.Type,
            m.QuantityBefore, m.QuantityChange, m.QuantityAfter, m.Note, m.CreatedAtUtc));
        if (db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true)
            return (await projection.ToListAsync(ct)).OrderByDescending(m => m.CreatedAtUtc).Take(250).ToArray();
        return await projection.OrderByDescending(m => m.CreatedAtUtc).Take(250).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SelectOption>> GetProductOptionsAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Products.AsNoTracking().OrderBy(p => p.Name)
            .Select(p => new SelectOption(p.Id, p.Name + " · " + p.Sku)).ToListAsync(ct);
    }

    public async Task RecordMovementAsync(Guid productId, InventoryMovementType type, int quantityChange,
        string? note, Guid? actorId = null, CancellationToken ct = default)
    {
        if (quantityChange == 0) throw new InvalidOperationException("Enter a non-zero quantity change.");
        if (type == InventoryMovementType.Restock && quantityChange < 0 || type == InventoryMovementType.Sale && quantityChange > 0)
            throw new InvalidOperationException("Restocks must add stock and sales must remove stock.");
        if (type == InventoryMovementType.Opening) throw new InvalidOperationException("Opening stock is only created with a new product.");
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var product = await db.Products.SingleOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found in this store.");
        var before = product.StockQuantity;
        var after = checked(before + quantityChange);
        if (after < 0) throw new InvalidOperationException("The movement would make stock negative.");
        product.StockQuantity = after;
        db.InventoryMovements.Add(new InventoryMovement { ProductId = product.Id, Type = type,
            QuantityBefore = before, QuantityChange = quantityChange, QuantityAfter = after,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(), CreatedByUserId = actorId });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<StoreSettingsDraft> GetSettingsAsync(CancellationToken ct = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(ct);
        return await db.Tenants.AsNoTracking().Where(t => t.Id == TenantId && t.IsActive)
            .Select(t => new StoreSettingsDraft { Name = t.Name, PrimaryColor = t.PrimaryColor,
                SecondaryColor = t.SecondaryColor, Currency = t.Currency,
                ContactEmail = t.ContactEmail, ContactPhone = t.ContactPhone })
            .SingleOrDefaultAsync(ct) ?? throw new InvalidOperationException("This store is unavailable.");
    }

    public async Task SaveSettingsAsync(StoreSettingsDraft draft, IBrowserFile? logoFile, CancellationToken ct = default)
    {
        if (!MailAddress.TryCreate(draft.ContactEmail, out _) && !string.IsNullOrWhiteSpace(draft.ContactEmail))
            throw new InvalidOperationException("Enter a valid contact email address.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(draft.PrimaryColor, "^#[0-9a-fA-F]{6}$") ||
            !System.Text.RegularExpressions.Regex.IsMatch(draft.SecondaryColor, "^#[0-9a-fA-F]{6}$"))
            throw new InvalidOperationException("Choose valid six-digit colors.");
        var supportedCurrencies = new[] { "USD", "EUR", "GBP", "MMK", "INR", "THB", "SGD", "CAD", "AUD" };
        if (!supportedCurrencies.Contains(draft.Currency, StringComparer.Ordinal))
            throw new InvalidOperationException("Choose a supported three-letter currency.");

        var storeName = draft.Name.Trim();
        if (storeName.Length is < 2 or > 120) throw new InvalidOperationException("Store names must contain 2–120 characters.");
        if ((draft.ContactPhone?.Length ?? 0) > 40) throw new InvalidOperationException("Contact phone numbers cannot exceed 40 characters.");
        var tenantId = TenantId;
        var newPath = logoFile is null ? null : await images.SaveAsync(tenantId, "branding", logoFile, ct);
        string? oldPath = null;
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(ct);
            var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Id == tenantId && t.IsActive, ct)
                ?? throw new InvalidOperationException("This store is unavailable.");
            oldPath = tenant.LogoPath;
            tenant.Name = storeName;
            tenant.PrimaryColor = draft.PrimaryColor;
            tenant.SecondaryColor = draft.SecondaryColor;
            tenant.Currency = draft.Currency;
            tenant.ContactEmail = string.IsNullOrWhiteSpace(draft.ContactEmail) ? null : draft.ContactEmail.Trim();
            tenant.ContactPhone = string.IsNullOrWhiteSpace(draft.ContactPhone) ? null : draft.ContactPhone.Trim();
            if (newPath is not null) tenant.LogoPath = newPath;
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            if (newPath is not null) images.Delete(newPath);
            throw;
        }
        if (newPath is not null) images.Delete(oldPath);
    }
}
