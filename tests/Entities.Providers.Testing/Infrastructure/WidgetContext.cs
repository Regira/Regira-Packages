using Microsoft.EntityFrameworkCore;
using Regira.Entities.EFcore.Extensions;

namespace Entities.Providers.Testing.Infrastructure;

public class WidgetContext(DbContextOptions<WidgetContext> options) : DbContext(options)
{
    public DbSet<Widget> Widgets { get; set; } = null!;
    public DbSet<Shelf> Shelves => Set<Shelf>();
    public DbSet<Bin> Bins => Set<Bin>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        // hides archived rows on every provider — the query builders only translate the opt-ins
        modelBuilder.SetArchivedQueryFilter();

        var shelf = modelBuilder.Entity<Shelf>();
        shelf.ComplexCollection(x => x.Labels, b => b.ToJson());
        shelf.ComplexProperty(x => x.Details, b =>
        {
            b.ToJson();
            b.ComplexCollection(x => x.Notes);
        });
        var bin = modelBuilder.Entity<Bin>();
        bin.HasKey(x => new { x.Aisle, x.Number });
        bin.Property(x => x.Number).ValueGeneratedNever();
        bin.ComplexCollection(x => x.Labels, b => b.ToJson());
    }
}
