namespace HCM.Domain.Common;

public abstract class ValueObject
{
    protected abstract IEnumerable<object?> GetEqualityComponents();

    public override bool Equals(object? obj) =>
        obj is ValueObject other && other.GetType() == GetType() &&
        GetEqualityComponents().SequenceEqual(other.GetEqualityComponents());

    public override int GetHashCode() =>
        GetEqualityComponents().Aggregate(17, (hash, c) => HashCode.Combine(hash, c));

    public static bool operator ==(ValueObject? a, ValueObject? b) => Equals(a, b);
    public static bool operator !=(ValueObject? a, ValueObject? b) => !Equals(a, b);
}

/// <summary>Monetary amount with ISO-4217 currency. Arithmetic is only allowed within one currency.</summary>
public sealed record Money(decimal Amount, string Currency)
{
    public static Money Zero(string currency) => new(0m, currency);

    public Money Add(Money other) { EnsureSameCurrency(other); return this with { Amount = Amount + other.Amount }; }
    public Money Subtract(Money other) { EnsureSameCurrency(other); return this with { Amount = Amount - other.Amount }; }
    public Money Multiply(decimal factor) => this with { Amount = Amount * factor };
    public Money Round(int decimals = 2, MidpointRounding mode = MidpointRounding.AwayFromZero) =>
        this with { Amount = Math.Round(Amount, decimals, mode) };

    public Money ConvertTo(string currency, decimal rate) => new(Amount * rate, currency);

    private void EnsureSameCurrency(Money other)
    {
        if (!string.Equals(Currency, other.Currency, StringComparison.OrdinalIgnoreCase))
            throw new DomainException($"Currency mismatch: {Currency} vs {other.Currency}.", "currency_mismatch");
    }

    public override string ToString() => $"{Amount:N2} {Currency}";
}

public sealed record DateRange
{
    public DateRange(DateOnly start, DateOnly end)
    {
        if (end < start) throw new DomainException("End date must be on or after start date.", "invalid_range");
        Start = start;
        End = end;
    }

    public DateOnly Start { get; }
    public DateOnly End { get; }

    public int TotalDays => End.DayNumber - Start.DayNumber + 1;

    public bool Contains(DateOnly date) => date >= Start && date <= End;
    public bool Overlaps(DateRange other) => Start <= other.End && other.Start <= End;

    public IEnumerable<DateOnly> Days()
    {
        for (var d = Start; d <= End; d = d.AddDays(1)) yield return d;
    }
}

public sealed record Address(
    string? Line1, string? Line2, string? City, string? State, string? PostalCode, string? CountryCode)
{
    /// <summary>One line for documents: "Tower B, Outer Ring Road, Bengaluru KA 560103, IN".</summary>
    public string Format() => string.Join(", ", new[]
    {
        Line1, Line2, string.Join(" ", new[] { City, State, PostalCode }.Where(p => !string.IsNullOrWhiteSpace(p))), CountryCode
    }.Where(p => !string.IsNullOrWhiteSpace(p)));
}

public sealed record GeoPoint(double Latitude, double Longitude)
{
    private const double EarthRadiusMeters = 6_371_000d;

    public double DistanceTo(GeoPoint other)
    {
        static double Rad(double deg) => deg * Math.PI / 180d;
        var dLat = Rad(other.Latitude - Latitude);
        var dLon = Rad(other.Longitude - Longitude);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(Rad(Latitude)) * Math.Cos(Rad(other.Latitude)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return EarthRadiusMeters * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}

/// <summary>Circular geofence used for mobile attendance.</summary>
public sealed record Geofence(double Latitude, double Longitude, int RadiusMeters)
{
    public bool Contains(GeoPoint point) => new GeoPoint(Latitude, Longitude).DistanceTo(point) <= RadiusMeters;
}

/// <summary>Translatable text stored as a culture → text map. Falls back to English, then any value.</summary>
public sealed class LocalizedText : Dictionary<string, string>
{
    public LocalizedText() : base(StringComparer.OrdinalIgnoreCase) { }

    public LocalizedText(string english) : this() => this["en"] = english;

    public string Resolve(string culture)
    {
        if (TryGetValue(culture, out var v) && !string.IsNullOrEmpty(v)) return v;
        var neutral = culture.Split('-')[0];
        if (TryGetValue(neutral, out v) && !string.IsNullOrEmpty(v)) return v;
        if (TryGetValue("en", out v)) return v;
        return Values.FirstOrDefault() ?? string.Empty;
    }

    public static LocalizedText Of(string en, string? ar = null)
    {
        var t = new LocalizedText(en);
        if (ar is not null) t["ar"] = ar;
        return t;
    }
}
