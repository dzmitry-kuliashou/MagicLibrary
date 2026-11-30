using MagicLibrary.Core.Aggregates;
using MagicLibrary.Core.Repositories.Documents;
using MagicLibrary.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MagicLibrary.IntegrationTests.Repositories.Documents;

[Collection(IntegrationTestCollection.Name)]
public sealed class IndexingJobRepositoryIntegrationTests : IAsyncLifetime
{
    private readonly ServiceProvider _serviceProvider;
    private readonly AsyncServiceScope _scope;
    private readonly IIndexingJobReadRepository _readRepository;
    private readonly IIndexingJobWriteRepository _writeRepository;

    public IndexingJobRepositoryIntegrationTests(PostgreSqlFixture fixture)
    {
        _serviceProvider = fixture.CreateServiceProvider();
        _scope = _serviceProvider.CreateAsyncScope();
        _readRepository = _scope.ServiceProvider.GetRequiredService<IIndexingJobReadRepository>();
        _writeRepository = _scope.ServiceProvider.GetRequiredService<IIndexingJobWriteRepository>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _serviceProvider.DisposeAsync();
    }

    [Fact]
    public async Task AnyRunningAsync_TracksStoredJobStatus()
    {
        var job = IndexingJob.Create(null);

        await _writeRepository.CreateAsync(job, CancellationToken.None);
        Assert.False(await _readRepository.AnyRunningAsync(CancellationToken.None));

        job.Start(DateTimeOffset.UtcNow);
        await _writeRepository.UpdateAsync(job, CancellationToken.None);
        Assert.True(await _readRepository.AnyRunningAsync(CancellationToken.None));

        job.Complete(DateTimeOffset.UtcNow);
        await _writeRepository.UpdateAsync(job, CancellationToken.None);
        Assert.False(await _readRepository.AnyRunningAsync(CancellationToken.None));
    }

    [Fact]
    public async Task GetRunningAsync_ReturnsOnlyStoredRunningJob()
    {
        var job = IndexingJob.Create(null);
        await _writeRepository.CreateAsync(job, CancellationToken.None);

        Assert.Null(await _readRepository.GetRunningAsync(CancellationToken.None));

        var startedAt = DateTimeOffset.UtcNow;
        const string progress = "Indexing page 1 of 3";
        job.Start(startedAt);
        job.UpdateIndexingProgress(progress);
        job.AddFileError("first.pdf", "First error.");
        await _writeRepository.UpdateAsync(job, CancellationToken.None);

        var runningJob = await _readRepository.GetRunningAsync(CancellationToken.None);

        Assert.NotNull(runningJob);
        Assert.Equal(job.Id, runningJob.Id);
        Assert.Equal(IndexingJobStatus.Running, runningJob.Status);
        Assert.Equal(startedAt, runningJob.StartedAt);
        Assert.Equal(progress, runningJob.Progress);
        var fileError = Assert.Single(runningJob.FileErrors);
        Assert.Equal("first.pdf", fileError.FileName);
        Assert.Equal("First error.", fileError.Message);

        job.Complete(DateTimeOffset.UtcNow);
        await _writeRepository.UpdateAsync(job, CancellationToken.None);

        Assert.Null(await _readRepository.GetRunningAsync(CancellationToken.None));
    }
}
