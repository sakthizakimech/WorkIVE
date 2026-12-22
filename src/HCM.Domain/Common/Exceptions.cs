namespace HCM.Domain.Common;

public class DomainException(string message, string code = "domain_error") : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class BusinessRuleValidationException(IBusinessRule rule) : DomainException(rule.Message, rule.Code)
{
    public IBusinessRule BrokenRule { get; } = rule;
}

public sealed class NotFoundException(string entity, object key)
    : DomainException($"{entity} '{key}' was not found.", "not_found")
{
    public string Entity { get; } = entity;
    public object Key { get; } = key;
}

public sealed class ForbiddenException(string message = "You do not have permission to perform this action.")
    : DomainException(message, "forbidden");

public sealed class ConflictException(string message) : DomainException(message, "conflict");

public interface IBusinessRule
{
    string Code { get; }
    string Message { get; }
    bool IsBroken();
}

/// <summary>Inline rule helper for concise invariant checks.</summary>
public sealed class Rule(bool broken, string code, string message) : IBusinessRule
{
    public string Code { get; } = code;
    public string Message { get; } = message;
    public bool IsBroken() => broken;

    public static void Ensure(bool condition, string code, string message)
    {
        if (!condition) throw new BusinessRuleValidationException(new Rule(true, code, message));
    }
}

public static class Guard
{
    public static string NotEmpty(string? value, string name, int maxLength = 500)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new DomainException($"{name} is required.", "required");
        var trimmed = value.Trim();
        if (trimmed.Length > maxLength) throw new DomainException($"{name} must be at most {maxLength} characters.", "too_long");
        return trimmed;
    }

    public static Guid NotEmpty(Guid value, string name)
    {
        if (value == Guid.Empty) throw new DomainException($"{name} is required.", "required");
        return value;
    }

    public static decimal NotNegative(decimal value, string name)
    {
        if (value < 0) throw new DomainException($"{name} cannot be negative.", "negative");
        return value;
    }

    public static T NotNull<T>(T? value, string name) where T : class =>
        value ?? throw new DomainException($"{name} is required.", "required");

    public static int Positive(int value, string name)
    {
        if (value <= 0) throw new DomainException($"{name} must be positive.", "not_positive");
        return value;
    }
}
