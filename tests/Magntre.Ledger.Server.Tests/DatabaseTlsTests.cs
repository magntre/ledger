using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Magntre.Ledger.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace Magntre.Ledger.Server.Tests;

public sealed class DatabaseTlsTests
{
    private const ushort MlKem1024 = 0x0202;
    private const int SslRequest = 80877103;
    private const ushort SupportedGroupsExtension = 10;

    [Fact]
    public async Task A_database_connection_offers_MLKEM1024_and_no_other_group()
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var environment = new Dictionary<string, string?>
        {
            [SchemaLockRequest.ConnectionVariable] = $"Host=127.0.0.1;Port={port};Database=ledger;Username=magntre_server",
        };
        var hello = ReadClientHelloAsync(listener, limit.Token);

        var code = await CommandLine.RunAsync(
            ["check"],
            environment,
            TlsStartup.Refusal,
            new StringWriter(),
            new StringWriter(),
            (_, _) => throw new InvalidOperationException("migrate must not run"),
            (request, token) => SchemaLock.CheckAsync(request, NullLogger.Instance, token),
            (_, _) => throw new InvalidOperationException("serve must not run"),
            (_, _) => throw new InvalidOperationException("status must not run"),
            limit.Token);

        Assert.Equal(CommandLine.Unchecked, code);
        var offered = SupportedGroups(await hello);
        Assert.Equal(new[] { MlKem1024 }, offered);
    }

    private static async Task<byte[]> ReadClientHelloAsync(TcpListener listener, CancellationToken cancellation)
    {
        using var client = await listener.AcceptTcpClientAsync(cancellation);
        listener.Stop();
        var stream = client.GetStream();
        var request = new byte[8];
        await stream.ReadExactlyAsync(request, cancellation);
        while (BinaryPrimitives.ReadInt32BigEndian(request.AsSpan(4)) != SslRequest)
        {
            await stream.WriteAsync("N"u8.ToArray(), cancellation);
            await stream.ReadExactlyAsync(request, cancellation);
        }

        await stream.WriteAsync("S"u8.ToArray(), cancellation);
        var header = new byte[5];
        await stream.ReadExactlyAsync(header, cancellation);
        var record = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3))];
        await stream.ReadExactlyAsync(record, cancellation);
        return record;
    }

    private static ushort[] SupportedGroups(ReadOnlySpan<byte> clientHello)
    {
        var rest = clientHello[(4 + 2 + 32)..];
        rest = rest[(1 + rest[0])..];
        rest = rest[(2 + BinaryPrimitives.ReadUInt16BigEndian(rest))..];
        rest = rest[(1 + rest[0])..];
        rest = rest.Slice(2, BinaryPrimitives.ReadUInt16BigEndian(rest));
        while (!rest.IsEmpty)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(rest[2..]);
            if (BinaryPrimitives.ReadUInt16BigEndian(rest) == SupportedGroupsExtension)
            {
                var list = rest.Slice(6, BinaryPrimitives.ReadUInt16BigEndian(rest[4..]));
                var groups = new ushort[list.Length / 2];
                for (var i = 0; i < groups.Length; i++)
                {
                    groups[i] = BinaryPrimitives.ReadUInt16BigEndian(list[(2 * i)..]);
                }

                return groups;
            }

            rest = rest[(4 + length)..];
        }

        return [];
    }
}
