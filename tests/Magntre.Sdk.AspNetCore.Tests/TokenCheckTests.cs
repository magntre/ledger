using System.Net;
using Grpc.Core;
using Grpc.Net.Client;
using Magntre.Sdk.AspNetCore.Tests.Protos;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore.Tests;

public sealed class TokenCheckTests(PluginHost host) : IClassFixture<PluginHost>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAcceptedCallReachesTheServiceWithItsClaims()
    {
        using var channel = host.Channel();

        var reply = await Call(channel, host.Token());

        Assert.Equal("tenant", reply.Tenant);
    }

    [Fact]
    public async Task ARefusedCallCarriesTheReasonAndIsNotServed()
    {
        using var channel = host.Channel();
        var served = host.Served;

        var failure = await Assert.ThrowsAsync<RpcException>(() => Call(channel));

        Assert.Equal(StatusCode.Unauthenticated, failure.StatusCode);
        Assert.Empty(failure.Status.Detail);
        Assert.Equal("MISSING_TOKEN", Reason(failure));
        Assert.Equal(served, host.Served);
    }

    [Theory]
    [InlineData(false, StatusCode.Unauthenticated, "MISSING_TOKEN")]
    [InlineData(true, StatusCode.PermissionDenied, "METHOD_NOT_LISTED")]
    public async Task AStreamingCallIsCheckedLikeAnyOther(bool withToken, StatusCode status, string reason)
    {
        using var channel = host.Channel();
        var served = host.Served;
        using var chat = new Service.ServiceClient(channel).Chat(
            Headers(withToken ? [host.Token()] : []), DateTime.UtcNow.AddSeconds(10), Cancellation);

        var failure = await Assert.ThrowsAsync<RpcException>(() => chat.ResponseStream.MoveNext(Cancellation));

        Assert.Equal(status, failure.StatusCode);
        Assert.Equal(reason, Reason(failure));
        Assert.Equal(served, host.Served);
    }

    [Fact]
    public async Task ATokenBoundToACertificatePassesOnlyOnAConnectionThatPresentsIt()
    {
        var caller = host.Caller();
        var token = host.Token(boundTo: caller.Certificate);
        using var own = host.Channel(caller);
        using var other = host.Channel(host.Caller());
        using var none = host.Channel();

        Assert.Equal("tenant", (await Call(own, token)).Tenant);
        foreach (var channel in new[] { other, none })
        {
            var failure = await Assert.ThrowsAsync<RpcException>(() => Call(channel, token));
            Assert.Equal("BINDING_MISMATCH", Reason(failure));
        }
    }

    [Fact]
    public async Task TwoAuthorizationEntriesAreRefused()
    {
        using var channel = host.Channel();

        var failure = await Assert.ThrowsAsync<RpcException>(() => Call(channel, host.Token(), host.Token()));

        Assert.Equal("MALFORMED", Reason(failure));
    }

    [Fact]
    public async Task TheMethodIsTheOneServedAndNotThePathAsSent()
    {
        using var channel = host.Channel();

        var reply = await SendAsIs(channel, "TEST.Service", "CALL", [], host.Token());

        Assert.Equal("tenant", reply.Tenant);
    }

    [Fact]
    public async Task ACallIsRefusedBeforeItsMessageIsRead()
    {
        byte[] unreadable = [0xff];
        using var channel = host.Channel();

        var withoutToken = await Assert.ThrowsAsync<RpcException>(
            () => SendAsIs(channel, "test.Service", "Call", unreadable));
        var withToken = await Assert.ThrowsAsync<RpcException>(
            () => SendAsIs(channel, "test.Service", "Call", unreadable, host.Token()));

        Assert.Equal("MISSING_TOKEN", Reason(withoutToken));
        Assert.Equal(StatusCode.Unknown, withToken.StatusCode);
    }

    [Fact]
    public async Task UntilAKeySetIsHeldCallsAreUnavailableAndTheFailedFetchIsLogged()
    {
        await using var starting = new PluginHost { FetchKeys = _ => throw new IOException("no core there") };
        await starting.InitializeAsync();
        using var channel = starting.Channel();

        var failure = await Assert.ThrowsAsync<RpcException>(() => Call(channel, starting.Token()));

        Assert.Equal(StatusCode.Unavailable, failure.StatusCode);
        Assert.Equal("KEY_SET_UNAVAILABLE", Reason(failure));
        await PluginHost.Until(() => starting.Log.Lines.Any(line => line.Text.StartsWith(
            "The key set fetch failed: no core there", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(false, "16", "MISSING_TOKEN")]
    [InlineData(true, "7", "METHOD_NOT_LISTED")]
    public async Task ARouteThatIsNotGrpcIsNotServed(bool withToken, string status, string reason)
    {
        using var client = new HttpClient(host.Handler())
        {
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://localhost:{host.Port}/plain")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        if (withToken)
        {
            request.Headers.Add("authorization", host.Token());
        }

        var served = host.Served;

        using var response = await client.SendAsync(request, Cancellation);

        Assert.Equal([status], response.Headers.GetValues("grpc-status"));
        Assert.Equal([reason], response.Headers.GetValues("magntre-token-reason"));
        Assert.Empty(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal(served, host.Served);
    }

    [Fact]
    public async Task AListenerWithoutThePlatformTlsServesNothing()
    {
        using var channel = GrpcChannel.ForAddress($"http://localhost:{host.PlainPort}");
        var served = host.Served;

        var failure = await Assert.ThrowsAsync<RpcException>(() => Call(channel, host.Token()));

        Assert.Equal(StatusCode.Internal, failure.StatusCode);
        Assert.Equal(served, host.Served);
        Assert.Contains(host.Log.Lines, line =>
            line.Level == LogLevel.Error && line.Text.Contains("without UsePlatformTls", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheLogSaysWhoWasRefusedAndNeverHoldsTheToken()
    {
        using var channel = host.Channel();
        var token = host.Token(PluginHost.Now - 120, PluginHost.Now - 60);

        await Assert.ThrowsAsync<RpcException>(() => Call(channel, token));

        var line = Assert.Single(host.Log.Lines, line => line.Text.Contains("EXPIRED", StringComparison.Ordinal));
        Assert.Contains("/test.Service/Call", line.Text, StringComparison.Ordinal);
        Assert.Contains("sub caller, jti id", line.Text, StringComparison.Ordinal);
        foreach (var part in token["Bearer ".Length..].Split('.'))
        {
            Assert.DoesNotContain(host.Log.Lines, logged => logged.Text.Contains(part, StringComparison.Ordinal));
        }
    }

    private static async Task<Reply> Call(GrpcChannel channel, params string[] authorization) =>
        await new Service.ServiceClient(channel).CallAsync(
            new Request(), Headers(authorization), cancellationToken: Cancellation);

    private static async Task<Reply> SendAsIs(
        GrpcChannel channel,
        string service,
        string name,
        byte[] message,
        params string[] authorization)
    {
        var method = new Method<byte[], Reply>(
            MethodType.Unary,
            service,
            name,
            Marshallers.Create(sent => sent, received => received),
            Marshallers.Create(_ => [], Reply.Parser.ParseFrom));
        using var call = channel.CreateCallInvoker().AsyncUnaryCall(
            method, null, new CallOptions(Headers(authorization), cancellationToken: Cancellation), message);
        return await call.ResponseAsync;
    }

    private static Metadata Headers(string[] authorization)
    {
        var headers = new Metadata();
        foreach (var value in authorization)
        {
            headers.Add("authorization", value);
        }

        return headers;
    }

    private static string? Reason(RpcException failure) => failure.Trailers.GetValue("magntre-token-reason");
}
