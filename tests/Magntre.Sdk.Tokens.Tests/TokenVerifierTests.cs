namespace Magntre.Sdk.Tokens.Tests;

public sealed class TokenVerifierTests : IDisposable
{
    private const long Now = 1_800_000_000;

    private readonly Signer signer = new();
    private readonly TestClock clock = TestClock.AtSecond(Now);

    [Theory]
    [InlineData(long.MaxValue - 60, long.MaxValue, RefusalReason.NotYetValid)]
    [InlineData(long.MaxValue, long.MinValue, RefusalReason.BadLifetime)]
    [InlineData(long.MinValue, long.MaxValue, RefusalReason.BadLifetime)]
    [InlineData(long.MinValue, long.MinValue + 60, RefusalReason.Expired)]
    public void TimesAtTheLimitsOfTheTypeAreRefusedWithoutOverflow(long issuedAt, long expires, RefusalReason reason) =>
        Assert.Equal(reason, Refusal(Signer.Claims(issuedAt, expires)).Reason);

    [Theory]
    [InlineData(Now - 90, Now - 30)]
    [InlineData(Now + 30, Now + 90)]
    public void TheClockIsReadInWholeSeconds(long issuedAt, long expires)
    {
        clock.Now = DateTimeOffset.FromUnixTimeMilliseconds((Now * 1000) + 999);

        Assert.IsType<Accepted>(Verify(Signer.Claims(issuedAt, expires)));
    }

    [Theory]
    [InlineData("""
        ,"extra":"\ud800"
        """)]
    [InlineData("""
        ,"\udc00":1
        """)]
    public void AnUnpairedSurrogateMakesTheTokenMalformed(string extra) =>
        Assert.Equal(RefusalReason.Malformed, Refusal(Signer.Claims(Now, Now + 60, extra)).Reason);

    [Fact]
    public void AnUnknownClaimMayBeNestedAsDeepAsTheTokenHolds()
    {
        var extra = $",\"extra\":{new string('[', 500)}{new string(']', 500)}";

        Assert.IsType<Accepted>(Verify(Signer.Claims(Now, Now + 60, extra)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bearer ")]
    [InlineData("Bearer ..")]
    [InlineData("Bearer é.é.é")]
    [InlineData("Bearer e30.e30.e30")]
    [InlineData("Bearer bnVsbA.e30.")]
    [InlineData(null)]
    public void RubbishIsRefusedAsMalformed(string? authorization)
    {
        var result = Verifier().Verify([authorization!], Signer.Method, null, signer.KeySet(clock));

        Assert.Equal(RefusalReason.Malformed, Assert.IsType<RefusedBeforeSignature>(result).Reason);
    }

    [Fact]
    public void ARefusalAfterTheSignatureNamesTheCallerAndTheToken()
    {
        var refusal = Assert.IsType<RefusedAfterSignature>(Refusal(Signer.Claims(Now, Now + 60, ",\"cnf\":1")));

        Assert.Equal(("caller", "id", null, null), (refusal.Subject, refusal.TokenId, refusal.IssuedAt, refusal.Expires));
    }

    [Fact]
    public void ARestrictedTokenIsRefusedWithTheNamesOfItsDimensions()
    {
        var claims = Signer.Claims(
            Now, Now + 60, ""","only":[{"b":{"equals":["secret"]}},{"b":{"prefix":["x"]},"a":{"equals":["y"]}}]""");

        var result = Verifier().Verify(
            [signer.Authorization(claims, "magntre-restricted+jwt")], Signer.Method, null, signer.KeySet(clock));

        var refusal = Assert.IsType<RefusedAfterSignature>(result);
        Assert.Equal(RefusalReason.RestrictionNotEnforced, refusal.Reason);
        Assert.Equal(["a", "b"], refusal.Dimensions);
    }

    [Fact]
    public void ARefusalAboutTimeAlsoCarriesTheTimes()
    {
        var refusal = Assert.IsType<RefusedAfterSignature>(Refusal(Signer.Claims(Now - 120, Now - 60)));

        Assert.Equal(
            (RefusalReason.Expired, "caller", "id", Now - 120, Now - 60),
            (refusal.Reason, refusal.Subject, refusal.TokenId, refusal.IssuedAt, refusal.Expires));
    }

    [Fact]
    public void ARefusalThatIsNotAboutTimeCarriesNoTimes()
    {
        var result = Verifier().Verify(
            [signer.Authorization(Signer.Claims(Now, Now + 60))], "/test.Service/Other", null, signer.KeySet(clock));

        var refusal = Assert.IsType<RefusedAfterSignature>(result);
        Assert.Equal(
            (RefusalReason.MethodNotListed, "caller", "id", null, null),
            (refusal.Reason, refusal.Subject, refusal.TokenId, refusal.IssuedAt, refusal.Expires));
    }

    [Fact]
    public void AKeySetGrowsOldByElapsedTimeWhateverTheClockSays()
    {
        var keys = signer.KeySet(clock);
        clock.Elapse(TimeSpan.FromMinutes(10) + TimeSpan.FromMilliseconds(1));
        clock.Now -= TimeSpan.FromHours(1);

        Assert.False(keys.IsUsable(clock));
    }

    [Fact]
    public void AKeySetWhoseFetchStartsLaterThanNowIsNotUsable()
    {
        var keys = KeySet.Parse($$"""{"keys":[{{signer.Jwk}}]}""", clock.GetTimestamp() + 1)!;

        Assert.False(keys.IsUsable(clock));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{"keys":null}""")]
    [InlineData("""{"keys":[1]}""")]
    [InlineData("""{"keys":[],"keys":[]}""")]
    [InlineData("""{"keys":[{"priv":null}]}""")]
    public void AFetchThatIsNotAKeySetOrShowsAPrivateKeyFails(string jwks) =>
        Assert.Null(KeySet.Parse(jwks, 0));

    [Fact]
    public void AKeySetWithNoKeyForTheVerifierFails() =>
        Assert.Null(KeySet.Parse("""{"keys":[null,{"kty":"RSA"}]}""", clock.GetTimestamp()));

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("é")]
    public void AnIssuerOrAudienceNoTokenCanCarryIsRejectedAtStart(string value)
    {
        Assert.Throws<ArgumentException>(() => new TokenVerifier(value, "audience", clock));
        Assert.Throws<ArgumentException>(() => new TokenVerifier("issuer", value, clock));
    }

    [Fact]
    public void EveryReasonHasTheNameTheSpecificationGivesIt() =>
        Assert.Equal(
            [
                "KEY_SET_UNAVAILABLE", "MISSING_TOKEN", "MALFORMED", "UNKNOWN_KEY", "BAD_SIGNATURE", "BAD_LIFETIME",
                "EXPIRED", "NOT_YET_VALID", "WRONG_ISSUER", "WRONG_AUDIENCE", "BINDING_MISMATCH", "METHOD_NOT_LISTED",
                "RESTRICTION_NOT_ENFORCED",
            ],
            Enum.GetValues<RefusalReason>().Select(reason => reason.Name()));

    public void Dispose() => signer.Dispose();

    private TokenVerifier Verifier() => new("issuer", "audience", clock);

    private Verification Verify(string claims) =>
        Verifier().Verify([signer.Authorization(claims)], Signer.Method, null, signer.KeySet(clock));

    private Refused Refusal(string claims) => Assert.IsType<Refused>(Verify(claims), exactMatch: false);
}
