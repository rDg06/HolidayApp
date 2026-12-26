namespace Triply.Application.Services;

/// <summary>O que ficou feito, ou a mensagem a mostrar.</summary>
public sealed record ServiceResult<T>(SharingStatus Status, T? Value = null, string? Error = null) where T : class
{
    public static ServiceResult<T> NotFound { get; } = new(SharingStatus.NotFound);
    public static ServiceResult<T> Ok(T value) => new(SharingStatus.Ok, value);
    public static ServiceResult<T> Invalid(string error) => new(SharingStatus.Invalid, Error: error);
    public static ServiceResult<T> Conflict(string error) => new(SharingStatus.Conflict, Error: error);
    public static ServiceResult<T> Forbidden(string error) => new(SharingStatus.Forbidden, Error: error);
}
