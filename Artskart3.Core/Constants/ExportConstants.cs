namespace Artskart3.Core.Constants;

public static class ExportConstants
{
    public const string AnonymousExportStartRateLimitPolicy = "anonymous-export-start";
    public const int AnonymousExportStartsPerMinute = 30;

    public const string AnonymousSessionRateLimitPolicy = "anonymous-export-session";
    public const int AnonymousSessionsPerMinute = 60;
}
