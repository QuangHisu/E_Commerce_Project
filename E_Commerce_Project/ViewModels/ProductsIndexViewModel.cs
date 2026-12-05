using E_Commerce_Project.Models;

namespace E_Commerce_Project.ViewModels;

public sealed record ProductsIndexViewModel(
    ProductFilter Filter,
    IReadOnlyList<Product> Products,
    IReadOnlyList<string> Categories);
