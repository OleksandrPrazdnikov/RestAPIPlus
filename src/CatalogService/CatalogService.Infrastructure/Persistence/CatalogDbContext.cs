using CatalogService.Contracts;
using CatalogService.Domain.Entities;
using CatalogService.Domain.Events;
using CatalogService.Infrastructure.Messaging;
using CatalogService.Infrastructure.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;
using Shop.BuildingBlocks.Outbox;

namespace CatalogService.Infrastructure.Persistence;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Product> Products => Set<Product>();

    /// <summary>Transactional outbox: integration events waiting to be published to the message broker.</summary>
    public DbSet<OutboxRecord> OutboxMessages => Set<OutboxRecord>();

    /// <summary>Set when a save added outbox rows; the dispatch interceptor publishes them after the commit.</summary>
    internal bool HasNewOutboxMessages { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StageIntegrationEvents();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StageIntegrationEvents();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);
    }

    /// <summary>
    /// Turns the domain events of the tracked products into outbox rows. SaveChanges writes them in the same
    /// transaction as the products: either the change and its event are both stored, or neither is.
    /// </summary>
    private void StageIntegrationEvents()
    {
        var now = DateTimeOffset.UtcNow;
        var changed = ChangeTracker.Entries<Product>()
            .Select(e => e.Entity)
            .Where(p => p.DomainEvents.OfType<ProductChanged>().Any())
            .ToList();

        foreach (var product in changed)
        {
            var integrationEvent = new ProductUpdated(
                product.Id,
                product.Version,
                product.Name,
                product.Description,
                product.Image,
                product.CategoryId,
                product.Price,
                product.Amount);
            OutboxMessages.Add(OutboxRecord.From(OutboxMessage.Create(integrationEvent, CatalogIntegrationEvents.Registry, now)));
            product.ClearDomainEvents();
            HasNewOutboxMessages = true;
        }
    }
}
