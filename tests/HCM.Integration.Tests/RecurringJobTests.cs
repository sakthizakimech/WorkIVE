using System.Net.Http.Json;
using System.Text.Json;
using HCM.Application.Common.Abstractions;
using HCM.Application.Features.Jobs;
using HCM.Domain.Attendance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HCM.Integration.Tests;

/// <summary>
/// Runs the scheduled jobs the way the scheduler does, as the system identity. They change balances, attendance and sign-ins of
/// every tenant, so this class has a database of its own.
/// </summary>
public class RecurringJobTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>01:20 in Dubai two days from now: the hour in which the previous day's attendance is processed.</summary>
    private static readonly DateTime Now = DateTime.UtcNow.Date.AddDays(1).AddHours(21).AddMinutes(20);
    private static DateOnly LocalToday => DateOnly.FromDateTime(Now).AddDays(1);

    private sealed class FixedClock : IClock
    {
        private readonly SystemClock _real = new();
        public DateTime UtcNow => Now;
        public DateOnly TodayIn(string timeZoneId) => DateOnly.FromDateTime(ToLocal(UtcNow, timeZoneId));
        public DateTime ToLocal(DateTime utc, string timeZoneId) => _real.ToLocal(utc, timeZoneId);
        public DateTime ToUtc(DateTime local, string timeZoneId) => _real.ToUtc(local, timeZoneId);
        public TimeSpan OffsetFor(DateTime utc, string timeZoneId) => _real.OffsetFor(utc, timeZoneId);
    }

    /// <summary>The jobs swallow a tenant's failure and log it, so the log is what tells whether they worked.</summary>
    private sealed class Failures : ILogger<RecurringJobs>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> formatter)
        {
            if (level >= LogLevel.Error) Messages.Add($"{formatter(state, ex)}: {ex?.Message}");
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {text}");
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement;
    }

    private static async Task Run(WebApplicationFactory<Program> host, Func<RecurringJobs, Task> job)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var failures = new Failures();
        await job(ActivatorUtilities.CreateInstance<RecurringJobs>(scope.ServiceProvider, failures));
        Assert.Empty(failures.Messages);
    }

    [Fact]
    public async Task Every_scheduled_job_runs_for_every_tenant_and_does_its_work()
    {
        var admin = await factory.SignInAsync();
        var people = (await Json(await admin.GetAsync("/api/v1/employees?pageSize=200"))).GetProperty("items").EnumerateArray()
            .Where(e => e.GetProperty("status").GetString() == "Active").ToList();
        async Task<JsonElement> Person(string name) => await Json(await admin.GetAsync(
            $"/api/v1/employees/{people.Single(p => p.GetProperty("displayName").GetString() == name).GetProperty("id").GetGuid()}"));

        // A transfer that takes effect tomorrow, and somebody whose last day is today.
        var mover = await Person("Rahul Menon");
        var moverId = mover.GetProperty("id").GetGuid();
        var from = mover.GetProperty("departmentId").GetGuid();
        var company = mover.GetProperty("legalEntityId").GetGuid();
        var to = (await Json(await admin.GetAsync($"/api/v1/organization/departments?legalEntityId={company}"))).EnumerateArray()
            .Select(d => d.GetProperty("id").GetGuid()).First(d => d != from);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{moverId}/job", new
        {
            employeeId = moverId, kind = "Transfer", effectiveFrom = LocalToday, legalEntityId = company, departmentId = to, jobTitle = "Payroll specialist"
        }));
        Assert.Equal(from, (await Person("Rahul Menon")).GetProperty("departmentId").GetGuid());
        var leaver = (await Person("John Mathews")).GetProperty("id").GetGuid();
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{leaver}/separation", new
        {
            employeeId = leaver, type = "Resignation", noticeDate = today, lastWorkingDate = today, reason = "Moving abroad"
        }));
        await factory.SignInAsync(email: "employee@demo-hcm.example");

        await using var host = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<IClock, FixedClock>()));
        await Run(host, j => j.WorkflowSlaAsync(default));
        await Run(host, j => j.ScheduledJobChangesAsync(default));
        await Run(host, j => j.LeaverAccessAsync(default));
        await Run(host, j => j.DailyAttendanceAsync(default));
        await Run(host, j => j.DocumentExpiryAsync(default));
        await Run(host, j => j.MonthlyLeaveAccrualAsync(default));
        await Run(host, j => j.CarryForwardExpiryAsync(default));
        await Run(host, j => j.YearEndCarryForwardAsync(default));

        Assert.Equal(to, (await Person("Rahul Menon")).GetProperty("departmentId").GetGuid());
        await Assert.ThrowsAsync<HttpRequestException>(() => factory.SignInAsync(email: "employee@demo-hcm.example"));
        await using var scope = host.Services.CreateAsyncScope();
        var yesterday = LocalToday.AddDays(-1);
        Assert.True(await scope.ServiceProvider.GetRequiredService<IReadStore>().QueryAllTenants<AttendanceRecord>().AnyAsync(r => r.WorkDate == yesterday));
    }
}
