using HCM.Domain.Attendance;
using HCM.Domain.Common;
using HCM.Domain.Employees;
using HCM.Domain.Payroll;

namespace HCM.Domain.Tests;

public class RosterTests
{
    private static readonly Guid Tenant = Guid.NewGuid(), Employee = Guid.NewGuid(), Day = Guid.NewGuid(), Night = Guid.NewGuid();
    private static DateOnly D(int day, int month = 3) => new(2026, month, day);

    [Fact]
    public void Cover_in_the_middle_of_a_standing_shift_leaves_the_shift_on_both_sides()
    {
        var standing = ShiftAssignment.Create(Tenant, Employee, Day, D(1), null);
        var (keep, rest) = standing.CarveOut(D(10), D(12));
        Assert.True(keep);
        Assert.Equal((D(1), D(9)), (standing.EffectiveFrom, standing.EffectiveTo));
        Assert.Equal((D(13), (DateOnly?)null, Day), (rest!.EffectiveFrom, rest.EffectiveTo, rest.ShiftId));
    }

    [Fact]
    public void An_assignment_that_starts_inside_the_new_period_and_runs_past_it_keeps_its_tail()
    {
        var later = ShiftAssignment.Create(Tenant, Employee, Night, D(11), D(30));
        var (keep, rest) = later.CarveOut(D(10), D(12));
        Assert.True(keep);
        Assert.Null(rest);
        Assert.Equal((D(13), D(30)), (later.EffectiveFrom, later.EffectiveTo));

        var inside = ShiftAssignment.Create(Tenant, Employee, Night, D(11), D(12));
        Assert.False(inside.CarveOut(D(10), D(12)).Keep);
        // An open-ended new shift replaces everything after its start.
        Assert.False(ShiftAssignment.Create(Tenant, Employee, Night, D(11), null).CarveOut(D(10), null).Keep);
    }

    [Fact]
    public void Drafts_do_not_change_what_is_published_until_published()
    {
        var row = RosterDay.Create(Tenant, Employee, D(1));
        row.Draft(RosterPlan.Of(RosterDayType.Work, Day, null), RosterSource.Manual, null);
        Assert.Null(row.Published);
        Assert.True(row.Publish(DateTime.UtcNow));
        row.Draft(RosterPlan.Of(RosterDayType.Off, null, null), RosterSource.Manual, null);
        Assert.Equal(Day, row.Published!.ShiftId);
        Assert.Equal(RosterDayType.Off, row.Planned!.Type);
        // Putting it back is no draft; clearing the day is one, and publishing it leaves no plan.
        row.Draft(RosterPlan.Of(RosterDayType.Work, Day, null), RosterSource.Manual, null);
        Assert.False(row.HasDraft);
        row.Draft(null, RosterSource.Manual, null);
        Assert.True(row.HasDraft);
        row.Publish(DateTime.UtcNow);
        Assert.Null(row.Published);
    }

    [Fact]
    public void A_rotation_repeats_and_can_start_anywhere_in_the_cycle()
    {
        var p = RosterPattern.Create(Tenant, "4x4", "4 on 4 off", Enumerable.Range(0, 8).Select(i => new PatternDay(i < 4 ? Day : null)));
        Assert.Equal("WWWWOOOOWW", string.Concat(Enumerable.Range(1, 10).Select(i => p.PlanFor(D(i), D(1)).Type == RosterDayType.Work ? 'W' : 'O')));
        Assert.Equal(RosterDayType.Off, p.PlanFor(D(1), D(1), offset: 4).Type);
        Assert.Equal(RosterDayType.Off, p.PlanFor(D(28, 2), D(1)).Type); // the day before the cycle starts is its last day
    }

    private static List<RosterCheckDay> Week(params (int Day, int Start, int Hours)[] shifts) => shifts.Select(s =>
    {
        var start = D(s.Day).ToDateTime(new TimeOnly(s.Start, 0));
        return new RosterCheckDay(D(s.Day), start, start.AddHours(s.Hours), s.Hours * 60, false);
    }).ToList();

    [Fact]
    public void Rest_hours_and_days_in_a_row_are_checked()
    {
        var limits = new RosterLimits(11 * 60, 48 * 60, 6, true);
        // 2 March 2026 is a Monday. A late shift followed by an early one leaves 8 hours.
        var rest = Assert.Single(RosterChecks.Check(Week((2, 14, 8), (3, 6, 8)), limits));
        Assert.Equal((RosterRuleKind.Rest, D(3), 8 * 60), (rest.Rule, rest.Date, rest.Actual));

        var seven = RosterChecks.Check(Week([.. Enumerable.Range(2, 7).Select(d => (d, 9, 8))]), limits);
        Assert.Contains(seven, b => b is { Rule: RosterRuleKind.ConsecutiveDays, Actual: 7 });
        Assert.Contains(seven, b => b is { Rule: RosterRuleKind.WeeklyHours, Actual: 56 * 60 });

        // Two busy weeks are judged separately, and a rule that is switched off reports nothing.
        Assert.Empty(RosterChecks.Check(Week((5, 9, 10), (6, 9, 10), (7, 9, 10), (8, 9, 10), (9, 9, 10), (10, 9, 10)), limits));
        Assert.Empty(RosterChecks.Check(Week((2, 14, 8), (3, 6, 8)), limits with { MinRestMinutes = null }));
    }

    [Theory]
    [InlineData(18, 24, 120)]  // 18:00–00:00
    [InlineData(20, 32, 480)]  // across the whole night
    [InlineData(9, 17, 0)]
    [InlineData(29, 31, 60)]   // 05:00–07:00 the next morning
    public void Night_minutes_are_counted_inside_the_window(int from, int to, int expected)
    {
        var day = new DateTime(2026, 3, 2);
        Assert.Equal(expected, NightWindow.Minutes(day.AddHours(from), day.AddHours(to), new(22, 0), new(6, 0)));
    }

    [Fact]
    public void Overtime_records_its_night_part_and_an_approval_never_exceeds_it()
    {
        var shift = Shift.Create(Tenant, "LATE", "Late", new(14, 0), new(22, 0), 0, 0, 0, []);
        var rule = OvertimeRule.Create(Tenant, "OT", 30, 1.25m, 1.5m, 2m, 0, 0, requiresApproval: true);
        var r = AttendanceRecord.Create(Tenant, Employee, D(2), shift.Id);
        r.AddPunch(new DateTime(2026, 3, 2, 14, 0, 0, DateTimeKind.Utc), PunchType.In, PunchSource.Web, null, null, false, null, null, null, null);
        r.AddPunch(new DateTime(2026, 3, 3, 1, 0, 0, DateTimeKind.Utc), PunchType.Out, PunchSource.Web, null, null, false, null, null, null, null);
        r.Recalculate(shift, rule, TimeSpan.Zero, false, false, 0, new(23, 0), new(6, 0));
        Assert.Equal((180, 120), (r.OvertimeMinutes, r.NightOvertimeMinutes));
        r.ApproveOvertime(180);
        var longer = Shift.Create(Tenant, "LONG", "Long", new(14, 0), new(0, 0), 0, 0, 0, []);
        r.Recalculate(longer, rule, TimeSpan.Zero, false, false, 0, new(23, 0), new(6, 0));
        Assert.Equal((60, 60), (r.OvertimeMinutes, r.ApprovedOvertimeMinutes));
    }

    [Fact]
    public void A_swap_goes_to_the_colleague_then_to_the_planner()
    {
        var other = Guid.NewGuid();
        var swap = ShiftSwap.Request(Tenant, Employee, D(1), other, null, null);
        Assert.Throws<BusinessRuleValidationException>(() => swap.Accept(Guid.NewGuid(), true));
        swap.Accept(other, needsApproval: true);
        swap.Decide(true, null);
        Assert.Equal(ShiftSwapStatus.Approved, swap.Status);
        Assert.Throws<BusinessRuleValidationException>(swap.Cancel);
        Assert.Throws<BusinessRuleValidationException>(() => ShiftSwap.Request(Tenant, Employee, D(1), Employee, null, null));
    }
}

public class StatutoryGapTests
{
    private static readonly PayComponent Basic = RuleContext.Component("BASIC");
    private static readonly PayComponent Bonus = RuleContext.Component("BONUS", recurring: false);

    [Fact]
    public void Singapore_bonus_is_capped_by_the_yearly_ceiling()
    {
        var rule = new SingaporePayrollRule();
        // Ordinary wages of 8,000 for twelve months use 96,000 of the 102,000: 6,000 of the bonus attracts CPF.
        var ctx = RuleContext.Build("SG", [(Basic, 8000), (Bonus, 20000)], nationality: "SG", monthIndex: 12) with
        {
            EarlierPayslips = Enumerable.Range(0, 11).Select(_ => (IReadOnlyDictionary<string, decimal>)new Dictionary<string, decimal> { ["BASIC"] = 9000 }).ToList()
        };
        Assert.Equal(14000m * 0.20m, RuleContext.Line(rule.CalculateStatutory(ctx), "CPF_EE"));
        // Without a bonus nothing changes; a bonus that fits is counted in full.
        Assert.Equal(1600m, RuleContext.Line(rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 9000)], nationality: "SG")), "CPF_EE"));
        Assert.Equal(1400m, RuleContext.Line(rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 5000), (Bonus, 2000)], nationality: "SG")), "CPF_EE"));
    }

    [Fact]
    public void Singapore_permanent_residents_pay_CPF_and_pass_holders_do_not()
    {
        var rule = new SingaporePayrollRule();
        IReadOnlyList<StatutoryLine> For(string nationality, SgPassType pass) =>
            rule.CalculateStatutory(RuleContext.Build("SG", [(Basic, 5000)], nationality: nationality) with { Profile = new StatutoryProfile(null, SgShgFund.None, pass) });
        Assert.Equal(1000m, RuleContext.Line(For("IN", SgPassType.PermanentResident), "CPF_EE"));
        Assert.DoesNotContain(For("IN", SgPassType.EmploymentPass), l => l.Code == "CPF_EE");
        Assert.DoesNotContain(For("IN", SgPassType.None), l => l.Code == "CPF_EE");
    }

    [Fact]
    public void United_States_warns_when_a_state_has_no_rate()
    {
        IPayrollCountryRule rule = new UsPayrollRule();
        Assert.Equal(2, rule.Warnings(RuleContext.Build("US", [(Basic, 5000)], state: "OR")).Count);
        Assert.Single(rule.Warnings(RuleContext.Build("US", [(Basic, 5000)])));
        Assert.Empty(rule.Warnings(RuleContext.Build("US", [(Basic, 5000)], state: "ca")));
        Assert.Empty(rule.Warnings(RuleContext.Build("US", [(Basic, 5000)], state: "OR", json: """{"stateTaxRates":{"OR":0.0875},"suta":{"OR":{"wageBase":[54300],"rate":[0.024]}}}""")));
    }

    [Fact]
    public void India_fixed_term_gratuity_is_pro_rata_after_one_year()
    {
        var rule = new IndiaPayrollRule();
        EndOfServiceResult For(ContractType type, DateOnly from, DateOnly to, string json = "{}") =>
            rule.CalculateEndOfService(new EndOfServiceContext("IN", from, to, 26000m, 60000m, TerminationType.EndOfContract, type, 0, json));
        Assert.Equal(30000m, For(ContractType.Fixed, new(2024, 4, 1), new(2026, 3, 31)).Amount); // two years: 15,000 a year
        Assert.Equal(0m, For(ContractType.Unlimited, new(2024, 4, 1), new(2026, 3, 31)).Amount);
        Assert.Equal(0m, For(ContractType.Fixed, new(2025, 6, 1), new(2026, 3, 31)).Amount);    // under a year
        Assert.Equal(0m, For(ContractType.Fixed, new(2023, 4, 1), new(2025, 3, 31)).Amount);    // before the Code applied
        Assert.True(For(ContractType.Fixed, new(2024, 4, 1), new(2026, 3, 31), """{"gratuityWageFloor":0.5}""").Amount > 30000m);
    }
}
