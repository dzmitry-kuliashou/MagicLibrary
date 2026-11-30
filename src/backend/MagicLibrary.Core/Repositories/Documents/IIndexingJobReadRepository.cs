using MagicLibrary.Core.Aggregates;

namespace MagicLibrary.Core.Repositories.Documents;

public interface IIndexingJobReadRepository : IDocumentReadRepository<IndexingJob>
{
    Task<bool> AnyRunningAsync(CancellationToken cancellationToken);

    Task<IndexingJob?> GetRunningAsync(CancellationToken cancellationToken);
}
