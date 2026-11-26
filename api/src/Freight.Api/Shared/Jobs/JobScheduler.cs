using System.Linq.Expressions;
using Hangfire;

namespace Freight.Api.Shared.Jobs;

/// <summary>Schedules background work. Jobs must be idempotent: they re-check state when they run.</summary>
public interface IJobScheduler
{
    void Schedule<T>(Expression<Func<T, Task>> job, TimeSpan delay);
    void Recurring<T>(string id, Expression<Func<T, Task>> job, string cron);
}

public class HangfireJobScheduler(IBackgroundJobClient jobs, IRecurringJobManager recurring) : IJobScheduler
{
    public void Schedule<T>(Expression<Func<T, Task>> job, TimeSpan delay) => jobs.Schedule(job, delay);
    public void Recurring<T>(string id, Expression<Func<T, Task>> job, string cron) => recurring.AddOrUpdate(id, job, cron);
}

/// <summary>Used when Jobs:Enabled is false (e.g. a read-only replica). Scheduled work is logged and dropped.</summary>
public class DisabledJobScheduler(ILogger<DisabledJobScheduler> log) : IJobScheduler
{
    public void Schedule<T>(Expression<Func<T, Task>> job, TimeSpan delay) =>
        log.LogWarning("Background jobs are disabled; not scheduling {Job} in {Delay}", job, delay);

    public void Recurring<T>(string id, Expression<Func<T, Task>> job, string cron) =>
        log.LogWarning("Background jobs are disabled; not registering recurring job {Id}", id);
}
