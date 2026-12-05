using E_Commerce_Project.Data;
using E_Commerce_Project.Models;
using E_Commerce_Project.ViewModels;
using Microsoft.AspNetCore.Mvc;
namespace E_Commerce_Project.Controllers;

public sealed class ProductsController(IProductRepository store) : Controller
{
    public async Task<IActionResult> Index([FromQuery] ProductFilter filter)
    {
        filter.Search = filter.Search?.Trim();
        filter.Category = filter.Category?.Trim();
        var catalog = await store.GetAllAsync();
        var categories = catalog.Select(p => p.Category).Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct().OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!ModelState.IsValid)
            return View(new ProductsIndexViewModel(filter, Array.Empty<Product>(), categories));

        var products = catalog.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(filter.Search))
            products = products.Where(p => p.Name.Contains(filter.Search, StringComparison.OrdinalIgnoreCase) ||
                p.Description.Contains(filter.Search, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(filter.Category))
            products = products.Where(p => p.Category == filter.Category);
        if (filter.MinPrice.HasValue)
            products = products.Where(p => p.Price >= filter.MinPrice.Value);
        if (filter.MaxPrice.HasValue)
            products = products.Where(p => p.Price <= filter.MaxPrice.Value);
        if (filter.Availability == "in-stock")
            products = products.Where(p => p.Stock > 0);
        else if (filter.Availability == "out-of-stock")
            products = products.Where(p => p.Stock == 0);

        var sorted = filter.Sort switch
        {
            "price" => products.OrderBy(p => p.Price).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            "price-desc" => products.OrderByDescending(p => p.Price).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            "name-desc" => products.OrderByDescending(p => p.Name, StringComparer.OrdinalIgnoreCase),
            _ => products.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        };
        return View(new ProductsIndexViewModel(filter, sorted.ThenBy(p => p.Id).ToArray(), categories));
    }
    public async Task<IActionResult> Details(string id)
    {
        var p = (await store.GetAllAsync()).FirstOrDefault(p => p.Id == id);
        return p == null ? NotFound() : View(p);
    }
}
