using System.ComponentModel.DataAnnotations;

namespace Shop.Pages;

/// <summary>A product on sale. Its name is what a person typed, so it can hold anything.</summary>
public sealed class Product
{
    public int Id { get; set; }

    [Required]
    public string Name { get; set; } = "";

    [Range(1, 1000)]
    public int Price { get; set; }

    public bool Hidden { get; set; }
}

/// <summary>The products, in memory.</summary>
public sealed class Catalog
{
    private readonly List<Product> _products =
    [
        new() { Id = 1, Name = "Tea", Price = 4 },
        new() { Id = 2, Name = "Salt & <b>pepper</b>", Price = 12 },
        new() { Id = 3, Name = "Secret", Price = 1, Hidden = true },
    ];

    public IReadOnlyList<Product> All => _products;

    public Product? Find(int id) => _products.Find(p => p.Id == id);
}
