using System.Collections.Concurrent;
using System.Linq.Expressions;
using Freight.Api.Shared.Jobs;

namespace Freight.Api.IntegrationTests.Fakes;

/// <summary>Records scheduled jobs instead of running them; tests call the job methods directly.</summary>
public class FakeJobScheduler : IJobScheduler
{
    public record Scheduled(Type JobType, string Method, object?[] Args, TimeSpan Delay);

    public ConcurrentQueue<Scheduled> Jobs { get; } = new();

    public void Schedule<T>(Expression<Func<T, Task>> job, TimeSpan delay)
    {
        var call = (MethodCallExpression)job.Body;
        var args = call.Arguments.Select(a => Expression.Lambda(a).Compile().DynamicInvoke()).ToArray();
        Jobs.Enqueue(new Scheduled(typeof(T), call.Method.Name, args, delay));
    }

    public void Recurring<T>(string id, Expression<Func<T, Task>> job, string cron) { }

    public IEnumerable<Scheduled> For(string method, Guid loadId) =>
        Jobs.Where(j => j.Method == method && j.Args.Contains(loadId));
}
