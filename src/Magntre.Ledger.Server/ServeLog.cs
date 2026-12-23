using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal static partial class ServeLog
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Listening on {Address}. Core {Core}, expected issuer {Issuer}, target name {TargetName}. "
            + "The server certificate ends {CertificateEnds:u}.")]
    public static partial void Listening(
        ILogger logger, string address, string core, string issuer, string targetName, DateTime certificateEnds);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "A certificate from {Variable} has ended or ends within {Days} days, on {Ends:u}: {Subject}. "
            + "Replace it and restart the server.")]
    public static partial void CertificateEnding(
        ILogger logger, string variable, int days, DateTime ends, string subject);
}
