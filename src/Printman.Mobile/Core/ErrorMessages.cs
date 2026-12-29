using System.Globalization;

namespace Printman.Mobile.Core;

public static class ErrorMessages
{
    public static string Describe(Exception error) => error switch
    {
        ApiException e => e.Kind switch
        {
            ApiError.PinRequired => Loc.T("error_pin_required"),
            ApiError.Unauthorized => Loc.T("error_pin_invalid"),
            ApiError.InvalidPinFormat => Loc.T("error_pin_format"),
            ApiError.Unreachable => Loc.T("error_unreachable"),
            ApiError.Timeout => Loc.T("error_timeout"),
            ApiError.WebUiOff => Loc.T("error_ipp_only"),
            ApiError.Incompatible => Loc.T("error_incompatible"),
            ApiError.PayloadTooLarge => Loc.T("file_too_large", FormatBytes(e.MaxBytes)),
            ApiError.Http when e.Code is 401 or 403 => Loc.T("error_pin_invalid"),
            ApiError.Http => Loc.T("error_http", e.Code, e.ServerMessage ?? Loc.T("unknown")),
            _ => Loc.T("error_generic", e.Message),
        },
        _ => Loc.T("error_generic", error.Message),
    };

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        const double kb = 1024.0;
        if (bytes < kb) return $"{bytes} B";
        if (bytes < kb * kb) return string.Format(CultureInfo.InvariantCulture, "{0:F1} KB", bytes / kb);
        return string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", bytes / (kb * kb));
    }
}
