namespace Freight.Api.Modules.Release;

/// <summary>Timed release work. Implemented in Task 12; delivery schedules AutoReleaseAsync.</summary>
public class ReleaseJobs
{
    public Task AutoReleaseAsync(Guid loadId) => Task.CompletedTask;
}
