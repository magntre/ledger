using System.Net.Security;

namespace Magntre.Sdk.Tls.Tests;

public class ExactCertificateTests
{
    [Fact]
    public void OnlyThatCertificatePassesAndNoneIsSent()
    {
        var own = Pki.ServerCa.Listener().Certificate;
        var another = Pki.ServerCa.Listener().Certificate;
        var refusals = 0;

        var options = TlsClientProfile.Exactly(own, () => refusals++);
        var accepts = options.RemoteCertificateValidationCallback!;

        Assert.True(accepts(options, own, null, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.Equal(0, refusals);
        Assert.False(accepts(options, another, null, SslPolicyErrors.None));
        Assert.False(accepts(options, null, null, SslPolicyErrors.RemoteCertificateNotAvailable));
        Assert.Equal(2, refusals);
        Assert.Null(options.ClientCertificateContext);
        Assert.Null(options.ClientCertificates);
        Assert.Null(options.TargetHost);
    }
}
