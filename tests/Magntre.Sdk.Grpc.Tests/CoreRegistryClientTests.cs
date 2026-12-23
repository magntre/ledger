using System.Buffers.Text;
using System.Security.Authentication;
using System.Security.Cryptography;
using global::Grpc.Core;
using Magntre.Platform.V1;

namespace Magntre.Sdk.Grpc.Tests;

public sealed class CoreRegistryClientTests(StandInCore core) : IClassFixture<StandInCore>
{
    private readonly string secret = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    public async Task TheTargetItsScopesAndTheSecretReachTheCoreAndTheIgnoredScopesComeBack(string endOfSecret)
    {
        RegisterRequest? asked = null;
        string? authorization = null;
        core.Registry = (request, context) =>
        {
            asked = request;
            authorization = context.RequestHeaders.GetValue("authorization");
            return Task.FromResult(new RegisterResponse { IgnoredScopes = { "write", "read" } });
        };
        var client = new CoreRegistryClient(
            "localhost",
            core.Port,
            core.Authorities,
            Secret(endOfSecret),
            "target",
            [new TargetScope("read", ["/a.B/Get", "/a.B/List"]), new TargetScope("write", [])]);

        var ignored = await Register(client);

        Assert.Equal(["write", "read"], ignored);
        Assert.Equal("target", asked!.Target);
        Assert.Equal(["read", "write"], asked.Scopes.Select(scope => scope.Name));
        Assert.Equal(["/a.B/Get", "/a.B/List"], asked.Scopes[0].Methods);
        Assert.Empty(asked.Scopes[1].Methods);
        Assert.Equal($"Secret {secret}", authorization);
    }

    [Theory]
    [InlineData(StatusCode.Unavailable, true)]
    [InlineData(StatusCode.DeadlineExceeded, true)]
    [InlineData(StatusCode.Internal, true)]
    [InlineData(StatusCode.Unauthenticated, false)]
    [InlineData(StatusCode.PermissionDenied, false)]
    [InlineData(StatusCode.InvalidArgument, false)]
    [InlineData(StatusCode.ResourceExhausted, false)]
    [InlineData(StatusCode.Cancelled, false)]
    [InlineData(StatusCode.Unknown, false)]
    public async Task ARefusalSaysItsStatusWhyAndWhetherItMayPassSoon(StatusCode status, bool soon)
    {
        core.Registry = (_, _) => throw new RpcException(new Status(status, "the reason"));

        var refusal = await Assert.ThrowsAsync<RegistrationException>(() => Register(Client()));

        Assert.Equal(status.ToString(), refusal.Status);
        Assert.Equal("the reason", refusal.Message);
        Assert.Equal(soon, refusal.MayPassSoon);
        Assert.DoesNotContain(secret, refusal.ToString());
    }

    [Fact]
    public async Task ACoreOfAnotherAuthorityIsAFailureThatMayPassAndThatDoesNotShowTheSecret()
    {
        var client = new CoreRegistryClient(
            "localhost", core.Port, [TestCertificate.Root().Certificate], Secret(), "target", []);

        var refusal = await Assert.ThrowsAsync<RegistrationException>(() => Register(client));

        Assert.True(refusal.MayPassSoon);
        Assert.Contains(nameof(AuthenticationException), refusal.Message);
        Assert.DoesNotContain(secret, refusal.ToString());
    }

    [Fact]
    public async Task ACancelledRegistrationEndsAsCancelled()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        core.Registry = async (_, context) =>
        {
            asked.SetResult();
            await Task.Delay(Timeout.Infinite, context.CancellationToken);
            return new RegisterResponse();
        };
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var registration = Client().RegisterAsync(cancellation.Token);
        await await Task.WhenAny(asked.Task, registration);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => registration);
    }

    [Fact]
    public void ATargetWithoutANameIsRefused() =>
        Assert.Throws<ArgumentException>(() =>
            new CoreRegistryClient("localhost", core.Port, core.Authorities, Secret(), string.Empty, []));

    private static Task<IReadOnlyList<string>> Register(CoreRegistryClient client) =>
        client.RegisterAsync(TestContext.Current.CancellationToken);

    private CallerSecret Secret(string end = "")
    {
        Assert.True(CallerSecret.TryParse(secret + end, out var parsed));
        return parsed;
    }

    private CoreRegistryClient Client() => new("localhost", core.Port, core.Authorities, Secret(), "target", []);
}
