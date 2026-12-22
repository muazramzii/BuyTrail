namespace ProcureFlow.Domain.Common;

public enum ErrorKind { Validation, Rule, Conflict, Forbidden, NotFound, Unauthorized }

public sealed class AppException(
    ErrorKind kind,
    string code,
    string message,
    IReadOnlyDictionary<string, string[]>? errors = null) : Exception(message)
{
    public ErrorKind Kind { get; } = kind;
    public string Code { get; } = code;
    public IReadOnlyDictionary<string, string[]>? Errors { get; } = errors;
}

public static class Fail
{
    public static AppException Rule(string code, string message) => new(ErrorKind.Rule, code, message);
    public static AppException Conflict(string code, string message) => new(ErrorKind.Conflict, code, message);
    public static AppException Forbidden(string message, string code = "forbidden") => new(ErrorKind.Forbidden, code, message);
    public static AppException NotFound(string what) => new(ErrorKind.NotFound, "not_found", $"{what} was not found.");

    public static AppException Stale() => new(ErrorKind.Conflict, "stale_version",
        "This record was changed by someone else. Reload it and try again.");

    public static AppException Transition(string document, object from, string action) =>
        new(ErrorKind.Conflict, "invalid_transition", $"Cannot {action} a {document} in status {from}.");

    public static AppException Validation(string field, string message) =>
        new(ErrorKind.Validation, "validation_failed", message, new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>Collects field errors so a caller sees every problem at once.</summary>
public sealed class Validator
{
    private readonly Dictionary<string, List<string>> _errors = [];

    public Validator Check(bool ok, string field, string message)
    {
        if (ok) return this;
        if (!_errors.TryGetValue(field, out var list)) _errors[field] = list = [];
        list.Add(message);
        return this;
    }

    public Validator Text(string? value, string field, string label, int max, bool required = true, int min = 1)
    {
        var length = value?.Trim().Length ?? 0;
        if (required) Check(length >= min, field, min > 1 ? $"{label} must be at least {min} characters." : $"{label} is required.");
        return Check(length <= max, field, $"{label} must be {max} characters or fewer.");
    }

    public void ThrowIfInvalid()
    {
        if (_errors.Count == 0) return;
        throw new AppException(ErrorKind.Validation, "validation_failed", "One or more fields are invalid.",
            _errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
    }
}
