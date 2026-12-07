using System.Linq.Expressions;
using Hangfire;
using HCM.Application.Common.Abstractions;

namespace HCM.Infrastructure.Integrations;

/// <summary>Hangfire-backed job scheduler. Jobs resolve their target type from a fresh DI scope.</summary>
public sealed class HangfireBackgroundJobs(IBackgroundJobClient client, IRecurringJobManager recurring) : IBackgroundJobs
{
    public string Enqueue<T>(Expression<Func<T, Task>> job) => client.Enqueue(job);

    public string Schedule<T>(Expression<Func<T, Task>> job, TimeSpan delay) => client.Schedule(job, delay < TimeSpan.Zero ? TimeSpan.Zero : delay);

    public void Recurring<T>(string id, Expression<Func<T, Task>> job, string cron, string? timeZone = null) =>
        recurring.AddOrUpdate(id, job, cron, new RecurringJobOptions
        {
            TimeZone = timeZone is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timeZone)
        });

    public void RemoveRecurring(string id) => recurring.RemoveIfExists(id);
}
