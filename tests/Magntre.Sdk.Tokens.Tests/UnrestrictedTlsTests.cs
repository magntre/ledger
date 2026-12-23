using System.Runtime.Versioning;

namespace Magntre.Sdk.Tokens.Tests;

[SupportedOSPlatform("linux")]
public class UnrestrictedTlsTests
{
    private static readonly TestCertificate Root = TestCertificate.Root();

    [Fact]
    public void NoClientProfileIsMadeBeforeTheSettingIsLoaded() =>
        AssertAsksForTheLoad(Assert.Throws<InvalidOperationException>(
            () => new TlsClientProfile([Root.Certificate])));

    [Fact]
    public void NoServerProfileIsMadeBeforeTheSettingIsLoaded() =>
        AssertAsksForTheLoad(Assert.Throws<InvalidOperationException>(
            () => new TlsServerProfile(Root.Listener().WithPrivateKey(), [Root.Certificate], [Root.Certificate])));

    [Fact]
    public void ASettingThatLeavesAnotherGroupInForceIsRefused() =>
        Assert.Contains(
            "0x001d",
            Assert.Throws<InvalidOperationException>(() => PlatformTls.ApplyAndCheck(
                "openssl_conf = i\n[i]\nssl_conf = s\n[s]\nsystem_default = d\n[d]\nGroups = MLKEM1024:X25519\n")).Message,
            StringComparison.Ordinal);

    private static void AssertAsksForTheLoad(InvalidOperationException refused) =>
        Assert.Contains("PlatformTls.Load()", refused.Message, StringComparison.Ordinal);
}
