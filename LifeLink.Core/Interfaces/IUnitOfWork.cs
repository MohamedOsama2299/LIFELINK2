using LifeLink.Core.Entities;

namespace LifeLink.Core.Interfaces;

/// <summary>
/// Unit of Work pattern interface.
/// Coordinates the work of multiple repositories by maintaining a single database context transaction.
/// </summary>
public interface IUnitOfWork : IDisposable, IAsyncDisposable
{
    IGenericRepository<T> Repository<T>() where T : BaseEntity;
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<int> CompleteAsync(CancellationToken cancellationToken = default);
}
