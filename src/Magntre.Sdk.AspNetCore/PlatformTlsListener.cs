using System.Runtime.Versioning;
using Magntre.Sdk.Tokens;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace Magntre.Sdk.AspNetCore;

[SupportedOSPlatform("linux")]
public static class PlatformTlsListener
{
    public static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);

    public static ListenOptions UsePlatformTls(this ListenOptions listener, TlsServerProfile profile)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(profile);

        listener.Protocols = HttpProtocols.Http2;
        listener.UseHttps(new TlsHandshakeCallbackOptions
        {
            HandshakeTimeout = HandshakeTimeout,
            OnConnection = handshake =>
            {
                var connection = profile.NewConnection();
                handshake.Connection.Features.Set(connection);
                return ValueTask.FromResult(connection.Options);
            },
        });
        return listener;
    }
}
