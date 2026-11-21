namespace JodVyapar.Api.Common.Results;

/// <summary>
/// Outcome of a feature-service call: a value, "not found", field errors (camelCase field name to message),
/// or a <see cref="ServiceProblem"/> (e.g. 409 "not your turn", 429 "too many requests").
/// </summary>
public sealed class ServiceResult<T>
{
    private ServiceResult(T? value, bool isNotFound, IReadOnlyDictionary<string, string>? errors, ServiceProblem? problem = null)
    {
        Value = value;
        IsNotFound = isNotFound;
        Errors = errors;
        Problem = problem;
    }

    public T? Value { get; }
    public bool IsNotFound { get; }
    public IReadOnlyDictionary<string, string>? Errors { get; }
    public ServiceProblem? Problem { get; }

    public static ServiceResult<T> Ok(T value) => new(value, false, null);
    public static ServiceResult<T> NotFound() => new(default, true, null);
    public static ServiceResult<T> Invalid(string field, string message) => new(default, false, new Dictionary<string, string> { [field] = message });
    public static ServiceResult<T> Invalid(IReadOnlyDictionary<string, string> errors) => new(default, false, errors);
    public static ServiceResult<T> Fail(ServiceProblem problem) => new(default, false, null, problem);
}

/// <summary>A ProblemDetails response other than 400/404, with a machine-readable <see cref="Code"/>.</summary>
public sealed record ServiceProblem(int Status, string Code, string Title, string Detail)
{
    public static ServiceProblem Conflict(string code, string title, string detail) => new(StatusCodes.Status409Conflict, code, title, detail);
}

/// <summary>Result value of an action that returns no body.</summary>
public readonly record struct NoValue;
