using HCM.Domain.Attendance;
using HCM.Domain.Common;

namespace HCM.Domain.Tests;

public class ShiftTests
{
    [Fact]
    public void Day_shift_derives_required_minutes_and_thresholds()
    {
        var s = Shift.Create(Guid.NewGuid(), "gen", "General", new(9, 0), new(18, 0), 60, 15, 10, [DayOfWeek.Saturday, DayOfWeek.Sunday]);
        Assert.Equal("GEN", s.Code);
        Assert.Equal(540, s.ScheduledMinutes);
        Assert.Equal(480, s.RequiredMinutes);
        Assert.Equal(240, s.HalfDayThresholdMinutes);
        Assert.Equal(120, s.AbsentThresholdMinutes);
        Assert.False(s.CrossesMidnight);
    }

    [Fact]
    public void Night_shift_ends_the_next_day()
    {
        var s = Shift.Create(Guid.NewGuid(), "NGT", "Night", new(22, 0), new(6, 0), 30, 10, 10, []);
        Assert.True(s.CrossesMidnight);
        Assert.Equal(480, s.ScheduledMinutes);
        var (start, end) = s.ScheduleFor(new DateOnly(2026, 3, 2));
        Assert.Equal(new DateTime(2026, 3, 2, 22, 0, 0), start);
        Assert.Equal(new DateTime(2026, 3, 3, 6, 0, 0), end);
    }

    [Fact]
    public void Break_longer_than_shift_is_rejected() =>
        Assert.ThrowsAny<DomainException>(() => Shift.Create(Guid.NewGuid(), "X", "X", new(9, 0), new(10, 0), 90, 0, 0, []));

    [Fact]
    public void Flexible_core_hours_must_be_ordered() =>
        Assert.ThrowsAny<DomainException>(() => Shift.Create(Guid.NewGuid(), "F", "Flex", new(7, 0), new(19, 0), 60, 0, 0, [], true, new(15, 0), new(10, 0)));

    [Fact]
    public void Date_range_rejects_end_before_start() =>
        Assert.ThrowsAny<DomainException>(() => new DateRange(new(2026, 3, 2), new(2026, 3, 1)));
}
