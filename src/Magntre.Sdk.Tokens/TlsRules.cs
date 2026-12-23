using System.Buffers.Binary;
using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Authentication;

namespace Magntre.Sdk.Tokens;

[SupportedOSPlatform("linux")]
internal static class TlsRules
{
    private const ushort MlKem1024 = 0x0202;
    private const ushort SupportedGroupsExtension = 10;

    private static readonly Lazy<CipherSuitesPolicy> OneSuite =
        new(() => new([TlsCipherSuite.TLS_AES_256_GCM_SHA384]));

    public static CipherSuitesPolicy Suites => OneSuite.Value;

    public static void RequireGroup()
    {
        var offered = OfferedByThisProcess();
        if (offered is [MlKem1024])
        {
            return;
        }

        var found = string.Join(", ", offered.Select(group => $"0x{group:x4}"));
        throw new InvalidOperationException(
            $"TLS must offer the group MLKEM1024 (0x{MlKem1024:x4}) and no other. It offers {found}.");
    }

    private static ushort[] OfferedByThisProcess()
    {
        using var wire = new MemoryStream();
        using var stream = new SslStream(wire, leaveInnerStreamOpen: true);
        try
        {
            stream.AuthenticateAsClient(new SslClientAuthenticationOptions
            {
                TargetHost = "localhost",
                EnabledSslProtocols = SslProtocols.Tls13,
                CipherSuitesPolicy = Suites,
            });
        }
        catch (IOException)
        {
        }
        catch (Exception failure)
        {
            throw new InvalidOperationException(
                "OpenSSL cannot make a TLS connection with the group MLKEM1024. It needs OpenSSL 3.5 or later.",
                failure);
        }

        return SupportedGroups(wire.ToArray());
    }

    private static ushort[] SupportedGroups(ReadOnlySpan<byte> clientHello)
    {
        var rest = clientHello[(5 + 4 + 2 + 32)..];
        rest = rest[(1 + rest[0])..];
        rest = rest[(2 + BinaryPrimitives.ReadUInt16BigEndian(rest))..];
        rest = rest[(1 + rest[0])..];
        rest = rest.Slice(2, BinaryPrimitives.ReadUInt16BigEndian(rest));
        while (!rest.IsEmpty)
        {
            var type = BinaryPrimitives.ReadUInt16BigEndian(rest);
            var body = rest.Slice(4, BinaryPrimitives.ReadUInt16BigEndian(rest[2..]));
            if (type == SupportedGroupsExtension)
            {
                var groups = new ushort[BinaryPrimitives.ReadUInt16BigEndian(body) / 2];
                for (var i = 0; i < groups.Length; i++)
                {
                    groups[i] = BinaryPrimitives.ReadUInt16BigEndian(body[(2 + (2 * i))..]);
                }

                return groups;
            }

            rest = rest[(4 + body.Length)..];
        }

        return [];
    }
}
