using HCM.Domain.Common;

namespace HCM.Domain.Leave;

public sealed class Holiday : TenantEntity
{
    private Holiday() { }
    internal Holiday(Guid tenantId, DateOnly date, LocalizedText name, bool isOptional, bool isHalfDay)
    {
        TenantId = tenantId;
        Date = date;
        Name = name;
        IsOptional = isOptional;
        IsHalfDay = isHalfDay;
    }
    public Guid HolidayCalendarId { get; private set; }
    public DateOnly Date { get; private set; }
    public LocalizedText Name { get; private set; } = new();
    public bool IsOptional { get; private set; }
    public bool IsHalfDay { get; private set; }
}

/// <summary>Holiday calendar per country/location; assigned to branches.</summary>
public sealed class HolidayCalendar : TenantEntity, IAggregateRoot
{
    private readonly List<Holiday> _holidays = [];
    private HolidayCalendar() { }

    public string Name { get; private set; } = default!;
    public string CountryCode { get; private set; } = default!;
    public bool IsDefaultForCountry { get; private set; }
    public IReadOnlyCollection<Holiday> Holidays => _holidays.OrderBy(h => h.Date).ToList().AsReadOnly();

    public static HolidayCalendar Create(Guid tenantId, string name, string countryCode, bool isDefault) =>
        new() { TenantId = tenantId, Name = Guard.NotEmpty(name, nameof(name)), CountryCode = countryCode.ToUpperInvariant(), IsDefaultForCountry = isDefault };

    public void Rename(string name, bool isDefault) { Name = Guard.NotEmpty(name, nameof(name)); IsDefaultForCountry = isDefault; }

    public Holiday AddHoliday(DateOnly date, LocalizedText name, bool isOptional = false, bool isHalfDay = false)
    {
        Rule.Ensure(_holidays.All(h => h.Date != date), "duplicate_holiday", $"A holiday already exists on {date:yyyy-MM-dd}.");
        var holiday = new Holiday(TenantId, date, name, isOptional, isHalfDay);
        _holidays.Add(holiday);
        return holiday;
    }

    public void RemoveHoliday(Guid holidayId) => _holidays.RemoveAll(h => h.Id == holidayId);

    public bool IsHoliday(DateOnly date) => _holidays.Any(h => h.Date == date && !h.IsOptional);

    /// <summary>Copies all non-optional holidays of a year to another year (for fixed-date holidays).</summary>
    public void CopyYear(int fromYear, int toYear)
    {
        foreach (var h in _holidays.Where(h => h.Date.Year == fromYear).ToList())
        {
            var target = new DateOnly(toYear, h.Date.Month, Math.Min(h.Date.Day, DateTime.DaysInMonth(toYear, h.Date.Month)));
            if (_holidays.All(x => x.Date != target)) _holidays.Add(new Holiday(TenantId, target, h.Name, h.IsOptional, h.IsHalfDay));
        }
    }
}
