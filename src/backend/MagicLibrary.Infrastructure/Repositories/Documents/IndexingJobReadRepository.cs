using MagicLibrary.Core.Aggregates;
using MagicLibrary.Core.Repositories.Documents;
using MagicLibrary.Infrastructure.StorageModels.Documents;
using MagicLibrary.Infrastructure.StorageModels.Documents.Mappers;
using Marten;

namespace MagicLibrary.Infrastructure.Repositories.Documents;

internal sealed class IndexingJobReadRepository(IQuerySession querySession)
    : DocumentReadRepository<IndexingJob, IndexingJobDocument>(querySession), IIndexingJobReadRepository
{
    private readonly IQuerySession _querySession = querySession;

    protected override IndexingJob ToAggregate(IndexingJobDocument document) =>
        IndexingJobDocumentMapper.ToAggregate(document);

    public Task<bool> AnyRunningAsync(CancellationToken cancellationToken) =>
        _querySession.Query<IndexingJobDocument>()
            .Where(document => document.Status == IndexingJobStatus.Running)
            .AnyAsync(cancellationToken);

    public async Task<IndexingJob?> GetRunningAsync(CancellationToken cancellationToken)
    {
        var document = await _querySession.Query<IndexingJobDocument>()
            .Where(item => item.Status == IndexingJobStatus.Running)
            .FirstOrDefaultAsync(cancellationToken);

        return document is null ? null : ToAggregate(document);
    }
}
