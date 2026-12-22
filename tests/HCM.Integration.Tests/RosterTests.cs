using System.Net.Http.Json;
using System.Text.Json;

namespace HCM.Integration.Tests;

/// <summary>Roster planning end to end: standing shifts and cover, drafts and publishing, rules, templates, Excel and swaps.</summary>
[Collection(ApiCollection.Name)]
public class RosterTests(ApiFactory factory)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, $"{(int)r.StatusCode} {r.RequestMessage?.RequestUri}: {await r.Content.ReadAsStringAsync()}");
        var text = await r.Content.ReadAsStringAsync();
        return string.IsNullOrEmpty(text) ? default : JsonDocument.Parse(text).RootElement;
    }

    private static async Task<Guid> ShiftAsync(HttpClient c, string code, string start, string end, decimal allowance = 0) => (await Json(await c.PostAsJsonAsync("/api/v1/attendance/shifts", new
    {
        code, name = code, startTime = start, endTime = end, breakMinutes = 0, graceInMinutes = 0, graceOutMinutes = 0, weeklyOffDays = Array.Empty<string>(), color = "#0EA5E9", isActive = true, allowancePerDay = allowance
    }))).GetGuid();

    private static async Task<List<JsonElement>> PeopleAsync(HttpClient c) =>
        (await Json(await c.GetAsync("/api/v1/employees?pageSize=200&sort=hireDate"))).GetProperty("items").EnumerateArray().Where(e => e.GetProperty("status").GetString() == "Active").ToList();

    private static async Task<Dictionary<string, JsonElement>> DaysAsync(HttpClient c, Guid employee, string number, string from, string to) =>
        (await Json(await c.GetAsync($"/api/v1/attendance/roster/board?from={from}&to={to}&search={number}"))).GetProperty("rows").EnumerateArray()
            .Single(r => r.GetProperty("employeeId").GetGuid() == employee).GetProperty("days").EnumerateArray().ToDictionary(d => d.GetProperty("date").GetString()!);

    private static object Day(Guid employee, string date, string? type, Guid? shift = null) => new { employeeId = employee, date, type, shiftId = shift };

    [Fact]
    public async Task Cover_leaves_the_standing_shift_in_place_and_drafts_wait_for_publishing()
    {
        var admin = await factory.SignInAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var day = await ShiftAsync(admin, $"D{suffix}", "09:00:00", "17:00:00");
        var cover = await ShiftAsync(admin, $"C{suffix}", "11:00:00", "19:00:00");
        var person = (await PeopleAsync(admin))[0];
        var (id, number) = (person.GetProperty("id").GetGuid(), person.GetProperty("employeeNumber").GetString()!);

        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster", new { employeeIds = new[] { id }, shiftId = day, from = "2033-03-01", to = (string?)null }));
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster", new { employeeIds = new[] { id }, shiftId = cover, from = "2033-03-09", to = "2033-03-10" }));
        var plan = await DaysAsync(admin, id, number, "2033-03-07", "2033-03-13");
        Guid ShiftOn(string date) => plan[date].GetProperty("shiftId").GetGuid();
        Assert.Equal((day, cover, cover, day), (ShiftOn("2033-03-08"), ShiftOn("2033-03-09"), ShiftOn("2033-03-10"), ShiftOn("2033-03-11")));

        // A day off is a draft first: the planner sees it, and it is discarded or published.
        var saved = await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", new { days = new[] { Day(id, "2033-03-11", "Off") } }));
        Assert.Equal((1, false), (saved.GetProperty("changed").GetInt32(), saved.GetProperty("published").GetBoolean()));
        plan = await DaysAsync(admin, id, number, "2033-03-07", "2033-03-13");
        Assert.True(plan["2033-03-11"].GetProperty("isDraft").GetBoolean());
        Assert.Equal("Off", plan["2033-03-11"].GetProperty("type").GetString());
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/publish", new { from = "2033-03-07", to = "2033-03-13", employeeIds = new[] { id } }));
        plan = await DaysAsync(admin, id, number, "2033-03-07", "2033-03-13");
        Assert.False(plan["2033-03-11"].GetProperty("isDraft").GetBoolean());
        Assert.Equal("Roster", plan["2033-03-11"].GetProperty("origin").GetString());
    }

    [Fact]
    public async Task Publishing_a_change_corrects_attendance_that_is_already_recorded()
    {
        var admin = await factory.SignInAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var early = await ShiftAsync(admin, $"E{suffix}", "06:00:00", "14:00:00");
        var late = await ShiftAsync(admin, $"L{suffix}", "12:00:00", "20:00:00");
        var person = (await PeopleAsync(admin))[1];
        var (id, number) = (person.GetProperty("id").GetGuid(), person.GetProperty("employeeNumber").GetString()!);
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-5).ToString("yyyy-MM-dd");
        async Task RosterAsync(Guid shift)
        {
            await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", new { days = new[] { Day(id, date, "Work", shift) }, overrideReason = "Correction" }));
            await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/publish", new { from = date, to = date, employeeIds = new[] { id } }));
        }
        async Task<JsonElement> RecordAsync() => (await Json(await admin.GetAsync($"/api/v1/attendance/register?date={date}&pageSize=200"))).GetProperty("items").EnumerateArray()
            .Single(r => r.GetProperty("employeeId").GetGuid() == id);

        await RosterAsync(early);
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/process", new { date }));
        Assert.Equal($"E{suffix}", (await RecordAsync()).GetProperty("shiftName").GetString());
        await RosterAsync(late);
        Assert.Equal($"L{suffix}", (await RecordAsync()).GetProperty("shiftName").GetString());
    }

    [Fact]
    public async Task Rules_warn_or_block_and_an_override_needs_a_reason()
    {
        var admin = await factory.SignInAsync();
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var am = await ShiftAsync(admin, $"A{suffix}", "06:00:00", "14:00:00");
        var pm = await ShiftAsync(admin, $"P{suffix}", "14:00:00", "22:00:00");
        var id = (await PeopleAsync(admin))[2].GetProperty("id").GetGuid();
        object Body(string first, string second, string? reason = null) => new { days = new[] { Day(id, first, "Work", pm), Day(id, second, "Work", am) }, overrideReason = reason };

        var warned = await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", Body("2033-05-03", "2033-05-04")));
        Assert.Contains(warned.GetProperty("warnings").EnumerateArray(), w => w.GetProperty("rule").GetString() == "Rest" && w.GetProperty("actual").GetInt32() == 480 && !w.GetProperty("blocked").GetBoolean());

        await Json(await admin.PostAsJsonAsync("/api/v1/config/settings", new { key = "attendance.roster", scope = "Tenant", valueJson = """{"restRule":"Block"}""", effectiveFrom = "2020-01-01" }));
        try
        {
            var refused = await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", Body("2033-05-17", "2033-05-18"));
            Assert.False(refused.IsSuccessStatusCode);
            Assert.Contains("roster_rules", await refused.Content.ReadAsStringAsync());
            await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", Body("2033-05-17", "2033-05-18", "Two people are ill")));
        }
        finally
        {
            await Json(await admin.PostAsJsonAsync("/api/v1/config/settings", new { key = "attendance.roster", scope = "Tenant", valueJson = """{"restRule":"Warn"}""", effectiveFrom = "2020-01-01" }));
        }
    }

    [Fact]
    public async Task A_template_is_installed_rolled_out_in_two_crews_copied_exported_and_imported()
    {
        var admin = await factory.SignInAsync();
        var templates = await Json(await admin.GetAsync("/api/v1/attendance/roster-templates"));
        Assert.Equal(4, templates.GetArrayLength());
        foreach (var code in new[] { "SECURITY", "HOSPITAL", "RETAIL", "FACTORY" }) await Json(await admin.PostAsJsonAsync($"/api/v1/attendance/roster-templates/{code}", new { code }));
        var security = (await Json(await admin.GetAsync("/api/v1/attendance/roster-patterns"))).EnumerateArray().Single(p => p.GetProperty("code").GetString() == "SECURITY");
        Assert.Equal(16, security.GetProperty("days").GetArrayLength());

        var people = (await PeopleAsync(admin)).Skip(3).Take(2).Select(e => (Id: e.GetProperty("id").GetGuid(), Number: e.GetProperty("employeeNumber").GetString()!)).ToList();
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/pattern", new
        {
            patternId = security.GetProperty("id").GetGuid(), employeeIds = people.Select(p => p.Id), from = "2033-07-04", to = "2033-07-19", staggerDays = 4
        }));
        async Task<string> Row((Guid Id, string Number) p, string from, string to) =>
            string.Concat((await DaysAsync(admin, p.Id, p.Number, from, to)).OrderBy(d => d.Key).Select(d => d.Value.GetProperty("type").GetString() == "Off" ? '-' : 'W'));
        Assert.Equal("WWWW----WWWW----", await Row(people[0], "2033-07-04", "2033-07-19"));
        Assert.Equal("----WWWW----WWWW", await Row(people[1], "2033-07-04", "2033-07-19"));

        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/copy", new { sourceFrom = "2033-07-04", days = 8, targetFrom = "2033-08-01", repeat = 2, employeeIds = people.Select(p => p.Id) }));
        Assert.Equal("WWWW----WWWW----", await Row(people[0], "2033-08-01", "2033-08-16"));

        var file = await admin.GetAsync("/api/v1/attendance/roster/export?from=2033-07-04&to=2033-07-19");
        Assert.True(file.IsSuccessStatusCode, await file.Content.ReadAsStringAsync());
        var csv = $"EmployeeNumber,2033-07-04,2033-07-05\n{people[0].Number},OFF,NOSUCH\n";
        using var form = new MultipartFormDataContent { { new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(csv)) { Headers = { ContentType = new("text/csv") } }, "file", "roster.csv" } };
        var stored = await Json(await admin.PostAsync("/api/v1/files?category=roster-import", form));
        var imported = await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/import", new { fileId = stored.GetProperty("id").GetGuid() }));
        Assert.Equal(1, imported.GetProperty("changed").GetInt32());
        Assert.Contains("NOSUCH", imported.GetProperty("errors")[0].GetString());
        Assert.StartsWith("-WWW", await Row(people[0], "2033-07-04", "2033-07-19"));
    }

    [Fact]
    public async Task Staffing_rules_count_the_people_planned()
    {
        var admin = await factory.SignInAsync();
        var shift = await ShiftAsync(admin, $"S{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", "08:00:00", "16:00:00");
        var id = (await PeopleAsync(admin))[5].GetProperty("id").GetGuid();
        var rule = (await Json(await admin.PostAsJsonAsync("/api/v1/attendance/staffing-rules", new { name = "Gate", shiftId = shift, minimumStaff = 2 }))).GetGuid();
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", new { days = new[] { Day(id, "2033-09-06", "Work", shift) } }));
        var board = await Json(await admin.GetAsync("/api/v1/attendance/roster/board?from=2033-09-06&to=2033-09-07"));
        var cells = board.GetProperty("staffing").EnumerateArray().Single(s => s.GetProperty("ruleId").GetGuid() == rule).GetProperty("days").EnumerateArray().ToList();
        Assert.Equal((2, 1), (cells[0].GetProperty("required").GetInt32(), cells[0].GetProperty("planned").GetInt32()));
        var published = await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/publish", new { from = "2033-09-06", to = "2033-09-07", employeeIds = new[] { id } }));
        Assert.Contains("1 of 2", published.GetProperty("shortages")[0].GetString());
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/staffing-rules", new { id = rule, name = "Gate", shiftId = shift, minimumStaff = 2, isActive = false }));
    }

    [Fact]
    public async Task A_swap_agreed_by_the_colleague_and_approved_changes_both_rosters()
    {
        var admin = await factory.SignInAsync();
        var manager = await factory.SignInAsync(email: "manager@demo-hcm.example");
        var employee = await factory.SignInAsync(email: "employee@demo-hcm.example");
        async Task<JsonElement> MeAsync(HttpClient c) => await Json(await admin.GetAsync($"/api/v1/employees/{(await Json(await c.GetAsync("/api/v1/me"))).GetProperty("employeeId").GetGuid()}"));
        var a = await MeAsync(employee);
        var b = await MeAsync(manager);
        var (aId, bId) = (a.GetProperty("id").GetGuid(), b.GetProperty("id").GetGuid());
        var shift = await ShiftAsync(admin, $"W{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}", "08:00:00", "16:00:00");
        const string date = "2033-10-05";
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", new { days = new[] { Day(aId, date, "Work", shift), Day(bId, date, "Off") } }));

        // Drafts are not visible to the employee, and what is not published cannot be changed by someone without the permission.
        async Task<JsonElement> MyDayAsync(HttpClient c) => (await Json(await c.GetAsync($"/api/v1/me/roster?from={date}&to={date}"))).GetProperty("days")[0];
        Assert.False((await employee.PostAsJsonAsync("/api/v1/attendance/roster/days", new { days = new[] { Day(aId, date, "Off") } })).IsSuccessStatusCode);
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/publish", new { from = date, to = date, employeeIds = new[] { aId, bId } }));
        Assert.True((await MyDayAsync(employee)).GetProperty("canSwap").GetBoolean());

        Assert.Equal(a.GetProperty("departmentId").GetGuid(), b.GetProperty("departmentId").GetGuid());
        var swap = (await Json(await employee.PostAsJsonAsync("/api/v1/me/roster/swaps", new { date, colleagueId = bId, reason = "Exam" }))).GetGuid();
        await Json(await manager.PostAsJsonAsync($"/api/v1/me/roster/swaps/{swap}/answer", new { swapId = swap, accept = true }));
        Assert.Equal("Work", (await MyDayAsync(employee)).GetProperty("type").GetString()); // waits for the planner
        await Json(await admin.PostAsJsonAsync($"/api/v1/attendance/roster/swaps/{swap}/decision", new { swapId = swap, approve = true }));
        Assert.Equal("Off", (await MyDayAsync(employee)).GetProperty("type").GetString());
        Assert.Equal("Work", (await MyDayAsync(manager)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Night_overtime_and_shift_allowance_reach_the_payslip()
    {
        var admin = await factory.SignInAsync("mnc", "admin@mnc-hcm.example");
        var ae = (await Json(await admin.GetAsync("/api/v1/organization/legal-entities"))).EnumerateArray().First(e => e.GetProperty("countryCode").GetString() == "AE").GetProperty("id").GetGuid();
        var person = (await Json(await admin.GetAsync($"/api/v1/employees?pageSize=200&legalEntityId={ae}&sort=hireDate"))).GetProperty("items").EnumerateArray().Where(e => e.GetProperty("status").GetString() == "Active").ElementAt(3);
        var id = person.GetProperty("id").GetGuid();
        var rule = (await Json(await admin.PostAsJsonAsync("/api/v1/attendance/overtime-rules", new
        {
            name = "Night crew", minimumMinutes = 0, roundingMinutes = 0, workdayMultiplier = 1.25, weekendMultiplier = 1.5, holidayMultiplier = 2, nightMultiplier = 1.75, maxDailyMinutes = 600, maxMonthlyMinutes = 0,
            requiresApproval = false, isActive = true, legalEntityId = ae
        }))).GetGuid();
        var code = $"N{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var shift = (await Json(await admin.PostAsJsonAsync("/api/v1/attendance/shifts", new
        {
            code, name = code, startTime = "20:00:00", endTime = "04:00:00", breakMinutes = 0, graceInMinutes = 0, graceOutMinutes = 0, weeklyOffDays = Array.Empty<string>(), color = "#4338CA", isActive = true, allowancePerDay = 40, overtimeRuleId = rule
        }))).GetGuid();
        // Tuesday and Wednesday, worked 20:00 to 06:00: two hours of overtime each, all of it at night. The check-out is typed without a check-in on the second day.
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/days", new { days = new[] { Day(id, "2033-11-08", "Work", shift), Day(id, "2033-11-09", "Work", shift) } }));
        await Json(await admin.PostAsJsonAsync("/api/v1/attendance/roster/publish", new { from = "2033-11-08", to = "2033-11-09", employeeIds = new[] { id } }));
        await Json(await admin.PutAsJsonAsync("/api/v1/attendance/records", new { employeeId = id, workDate = "2033-11-08", checkIn = "20:00:00", checkOut = "06:00:00", reason = "Test" }));
        await Json(await admin.PutAsJsonAsync("/api/v1/attendance/records", new { employeeId = id, workDate = "2033-11-09", checkIn = "20:00:00", checkOut = (string?)null, reason = "Test" }));
        await Json(await admin.PutAsJsonAsync("/api/v1/attendance/records", new { employeeId = id, workDate = "2033-11-09", checkIn = (string?)null, checkOut = "06:00:00", reason = "Test" }));

        var run = (await Json(await admin.PostAsJsonAsync("/api/v1/payroll/runs", new { legalEntityId = ae, year = 2033, month = 11, runType = "OffCycle", periodStart = "2033-11-01", periodEnd = "2033-11-30", notes = "Night pay" }))).GetGuid();
        await Json(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{run}/calculate", new { runId = run, employeeIds = new[] { id } }));
        var summary = (await Json(await admin.GetAsync($"/api/v1/payroll/runs/{run}/payslips"))).GetProperty("items").EnumerateArray().Single();
        var slip = await Json(await admin.GetAsync($"/api/v1/payroll/payslips/{summary.GetProperty("id").GetGuid()}"));
        var lines = slip.GetProperty("lines").EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("amount").GetDecimal());
        Assert.Equal(4m, slip.GetProperty("overtimeHours").GetDecimal());
        Assert.Equal(80m, lines["SHIFT_ALLOW"]);
        // 4 h at the night rate of 1.75, not the workday rate of 1.25.
        var basic = (await Json(await admin.GetAsync($"/api/v1/employees/{id}"))).GetProperty("salaryHistory").EnumerateArray().First(h => h.GetProperty("effectiveTo").ValueKind == JsonValueKind.Null)
            .GetProperty("components").EnumerateArray().First(l => l.GetProperty("code").GetString() == "BASIC").GetProperty("amount").GetDecimal();
        Assert.Equal(Math.Round(basic / 240m * 4m * 1.75m, 2), lines["OT"]);
        await Json(await admin.PostAsJsonAsync($"/api/v1/payroll/runs/{run}/cancel", new { runId = run, reason = "Test" }));
    }

    [Fact]
    public async Task Leavers_lose_access_after_the_last_day_and_erasure_deletes_their_files()
    {
        var admin = await factory.SignInAsync();
        // Not one of the people other tests sign in as.
        var accounts = new List<string?>();
        foreach (var email in new[] { "admin", "hr", "manager", "employee" })
            accounts.Add((await Json(await (await factory.SignInAsync(email: $"{email}@demo-hcm.example")).GetAsync("/api/v1/me"))).GetProperty("employeeId").GetString());
        var leaver = (await PeopleAsync(admin)).Last(e => !accounts.Contains(e.GetProperty("id").GetString())).GetProperty("id").GetGuid();
        async Task<Guid> UploadAsync(string owner, Guid ownerId)
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4 passport"u8.ToArray()) { Headers = { ContentType = new("application/pdf") } }, "file", "passport.pdf" } };
            return (await Json(await admin.PostAsync($"/api/v1/files?category=documents&ownerType={owner}&ownerId={ownerId}", form))).GetProperty("id").GetGuid();
        }
        var file = await UploadAsync("Employee", leaver);
        Assert.True((await admin.GetAsync($"/api/v1/files/{file}")).IsSuccessStatusCode);

        var email2 = $"leaver-{Guid.NewGuid():N}@demo-hcm.example";
        await Json(await admin.PostAsJsonAsync("/api/v1/security/users", new { email = email2, displayName = "Leaver", employeeId = leaver, culture = "en", isTenantAdmin = false, groupIds = Array.Empty<Guid>(), password = ApiFactory.DemoPassword }));
        await factory.SignInAsync(email: email2);
        var last = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3).ToString("yyyy-MM-dd");
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{leaver}/separation", new { employeeId = leaver, type = "Resignation", noticeDate = last, lastWorkingDate = last, reason = "Moving abroad" }));
        Assert.True((await Json(await admin.PostAsJsonAsync("/api/v1/employees/leavers/revoke-access", new { }))).GetInt32() >= 1);
        Assert.Equal(0, (await Json(await admin.PostAsJsonAsync("/api/v1/employees/leavers/revoke-access", new { }))).GetInt32());
        await Assert.ThrowsAsync<HttpRequestException>(() => factory.SignInAsync(email: email2));

        foreach (var task in (await Json(await admin.GetAsync($"/api/v1/employees/{leaver}"))).GetProperty("checklist").EnumerateArray().Where(t => !t.GetProperty("isCompleted").GetBoolean()))
            await Json(await admin.PutAsJsonAsync($"/api/v1/employees/{leaver}/checklist/{task.GetProperty("id").GetGuid()}", new { employeeId = leaver, itemId = task.GetProperty("id").GetGuid(), completed = true }));
        await Json(await admin.PostAsJsonAsync($"/api/v1/employees/{leaver}/separation/complete", new { employeeId = leaver }));
        var request = (await Json(await admin.PostAsJsonAsync("/api/v1/privacy/requests", new { type = "Erasure", employeeId = leaver }))).GetGuid();
        await Json(await admin.PostAsJsonAsync($"/api/v1/privacy/requests/{request}/decision", new { id = request, decision = "Complete" }));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/files/{file}")).StatusCode);
    }
}
