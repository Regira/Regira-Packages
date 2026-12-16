using System.ComponentModel.DataAnnotations;

namespace Entities.Providers.Testing.Infrastructure;

/// <summary>A complex collection stored as JSON, behind a single key: its stored items are read with an IN list.</summary>
public class Shelf
{
    public int Id { get; set; }

    [MaxLength(64)]
    public string? Title { get; set; }

    public List<ShelfLabel> Labels { get; set; } = [];

    /// <summary>A complex property stored as JSON, with a collection inside it.</summary>
    public ShelfDetails Details { get; set; } = new();
}

public class ShelfDetails
{
    [MaxLength(32)]
    public string? Zone { get; set; }

    public List<ShelfLabel> Notes { get; set; } = [];
}

/// <summary>A complex collection stored as JSON, behind a composite key: its stored items are read with an OR of key equalities.</summary>
public class Bin
{
    [MaxLength(16)]
    public string Aisle { get; set; } = null!;

    public int Number { get; set; }

    public List<ShelfLabel> Labels { get; set; } = [];
}

public class ShelfLabel
{
    [MaxLength(32)]
    public string? Text { get; set; }
}
