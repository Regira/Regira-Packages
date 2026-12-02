using CsvHelper;

namespace Office.Csv.Testing.Infrastructure;

/// <summary>Mapped by the code CsvHelper's source generator writes.</summary>
[CsvRecord]
public partial class GeneratedProduct
{
    [CsvColumn("Product Name")]
    public string Title { get; set; } = "";
    public decimal Price { get; set; }
    [CsvIgnore]
    public string? Notes { get; set; }
}

/// <summary>A plain class with a property of a class type, which is no column.</summary>
public class Delivery
{
    public string Code { get; set; } = "";
    public Address? Address { get; set; }
}

public class Address
{
    public string? Street { get; set; }
}

/// <summary>A plain class: mapped by its public properties, with CsvHelper's attributes read by reflection.</summary>
public class Product
{
    [CsvColumn("Product Name", ["Name"])]
    public string Title { get; set; } = "";
    public decimal Price { get; set; }
    [CsvColumn(Optional = true)]
    public int? Stock { get; set; }
    [CsvFormat("yyyy-MM-dd")]
    public DateTime Released { get; set; }
    [CsvIgnore]
    public string? Notes { get; set; }
}
