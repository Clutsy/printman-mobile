namespace Printman.Mobile.Core;

public enum ApiError
{
    Unreachable,
    Timeout,
    PinRequired,
    Unauthorized,
    WebUiOff,
    Incompatible,
    Http,
    InvalidPinFormat,
    PayloadTooLarge,
    Unknown,
}

public sealed class ApiException : Exception
{
    public ApiError Kind { get; }
    public int Code { get; }
    public string? ServerMessage { get; }
    public long MaxBytes { get; }
    public bool WrongPin { get; }

    private ApiException(ApiError kind, string message, int code = 0, string? serverMessage = null,
        long maxBytes = 0, bool wrongPin = false, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
        Code = code;
        ServerMessage = serverMessage;
        MaxBytes = maxBytes;
        WrongPin = wrongPin;
    }

    public static ApiException Unreachable(Exception? inner = null) =>
        new(ApiError.Unreachable, "unreachable", inner: inner);
    public static ApiException Timeout(Exception? inner = null) =>
        new(ApiError.Timeout, "timeout", inner: inner);
    public static ApiException PinRequired() => new(ApiError.PinRequired, "pin_required");
    public static ApiException Unauthorized(bool wrongPin = false) =>
        new(ApiError.Unauthorized, "unauthorized", wrongPin: wrongPin);
    public static ApiException WebUiOff() => new(ApiError.WebUiOff, "web_ui_off");
    public static ApiException Incompatible() => new(ApiError.Incompatible, "incompatible");
    public static ApiException Http(int code, string? serverMessage = null) =>
        new(ApiError.Http, serverMessage ?? $"HTTP {code}", code, serverMessage);
    public static ApiException InvalidPinFormat() => new(ApiError.InvalidPinFormat, "pin_format");
    public static ApiException PayloadTooLarge(long maxBytes) =>
        new(ApiError.PayloadTooLarge, "too_large", maxBytes: maxBytes);
    public static ApiException Unknown(Exception? inner = null) =>
        new(ApiError.Unknown, inner?.Message ?? "unknown", inner: inner);
}
