using ErrorOr;
using MagicLibrary.Application.Errors;
using MagicLibrary.Application.Queries;
using MagicLibrary.Core.Aggregates;
using MagicLibrary.Core.Repositories.Documents;
using Moq;
using Xunit;

namespace MagicLibrary.UnitTests.Application.Queries;

public sealed class GetRunningIndexingJobQueryHandlerTests
{
    [Fact]
    public async Task Handle_RunningJobExists_ReturnsJob()
    {
        var job = IndexingJob.Create(null);
        job.Start(DateTimeOffset.UtcNow);
        var indexingJobReadRepository = new Mock<IIndexingJobReadRepository>();
        indexingJobReadRepository
            .Setup(repository => repository.GetRunningAsync(CancellationToken.None))
            .ReturnsAsync(job);
        var handler = new GetRunningIndexingJobQueryHandler(indexingJobReadRepository.Object);

        var result = await handler.Handle(
            new GetRunningIndexingJobQuery(),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(job.Id, result.Value.Id);
        Assert.Equal(IndexingJobStatus.Running, result.Value.Status);
    }

    [Fact]
    public async Task Handle_NoRunningJob_ReturnsNamedNotFoundError()
    {
        var indexingJobReadRepository = new Mock<IIndexingJobReadRepository>();
        indexingJobReadRepository
            .Setup(repository => repository.GetRunningAsync(CancellationToken.None))
            .ReturnsAsync((IndexingJob?)null);
        var handler = new GetRunningIndexingJobQueryHandler(indexingJobReadRepository.Object);

        var result = await handler.Handle(
            new GetRunningIndexingJobQuery(),
            CancellationToken.None);

        var error = Assert.Single(result.Errors);
        Assert.Equal(ErrorType.NotFound, error.Type);
        Assert.Equal(IndexingJobErrors.RunningIndexingJobNotFound.Code, error.Code);
    }
}
