using ErrorOr;
using MagicLibrary.Application.Errors;
using MagicLibrary.Core.Aggregates;
using MagicLibrary.Core.Repositories.Documents;
using MediatR;

namespace MagicLibrary.Application.Queries;

public sealed record GetRunningIndexingJobQuery : IRequest<ErrorOr<IndexingJob>>;

public sealed class GetRunningIndexingJobQueryHandler(
    IIndexingJobReadRepository indexingJobReadRepository)
    : IRequestHandler<GetRunningIndexingJobQuery, ErrorOr<IndexingJob>>
{
    public async Task<ErrorOr<IndexingJob>> Handle(
        GetRunningIndexingJobQuery request,
        CancellationToken cancellationToken)
    {
        var indexingJob = await indexingJobReadRepository.GetRunningAsync(cancellationToken);

        return indexingJob is null
            ? IndexingJobErrors.RunningIndexingJobNotFound
            : indexingJob;
    }
}
