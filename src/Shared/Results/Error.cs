namespace Shared.Results;

public sealed record Error(ErrorType Type, string Title, string Detail)
{
    public static Error Validation(string detail) => new(ErrorType.Validation, "Bad Request", detail);
    public static Error Unauthorized(string detail = "Authentication is required.") => new(ErrorType.Unauthorized, "Unauthorized", detail);
    public static Error Forbidden(string detail = "You do not have permission to perform this action.") => new(ErrorType.Forbidden, "Forbidden", detail);
    public static Error NotFound(string detail) => new(ErrorType.NotFound, "Not Found", detail);
    public static Error Conflict(string detail) => new(ErrorType.Conflict, "Conflict", detail);
    public static Error Unavailable(string detail) => new(ErrorType.Unavailable, "Service Unavailable", detail);
}
