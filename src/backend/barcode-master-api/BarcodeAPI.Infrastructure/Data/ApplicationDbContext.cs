using Microsoft.EntityFrameworkCore;
using BarcodeAPI.Domain.Entities;

namespace BarcodeAPI.Infrastructure.Data;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

#pragma warning disable CA1062 // An explicit null guard on modelBuilder would change exception behavior.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
#pragma warning restore CA1062
}
