using System.Security.Cryptography.X509Certificates;
using Magntre.Ledger.Persistence;
using Magntre.Platform.V1;
using Magntre.Sdk.Grpc.Tests;

namespace Magntre.Ledger.Server.Tests;

public sealed class ServeSettingsTests : IDisposable
{
    private readonly ServeFiles files = new();

    public void Dispose() => files.Dispose();

    private void Refused(int expected, params string[] phrases)
    {
        Assert.False(ServeSettings.TryLoad(files.Environment, false, out var settings, out var code, out var problem));

        Assert.Null(settings);
        Assert.Equal(expected, code);
        foreach (var phrase in phrases)
        {
            Assert.Contains(phrase, problem, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_good_environment_is_loaded()
    {
        var settings = files.Load();

        Assert.Contains("Username=magntre_server", settings.Database.ConnectionString, StringComparison.Ordinal);
        Assert.Equal("127.0.0.1:0", settings.Listen.ToString());
        Assert.Equal(("core.example:8443", "issuer", "audience"), (settings.CoreAddress, settings.Issuer, settings.TargetName));
        Assert.InRange(settings.CertificateEnds, DateTime.UtcNow.AddDays(89), DateTime.UtcNow.AddDays(91));
        Assert.DoesNotContain(files.Secret, settings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_core_is_told_the_target_name_the_ledgers_scopes_and_the_secret_of_the_file()
    {
        PlatformTls.Load();
        await using var core = new StandInCore();
        await core.InitializeAsync();
        RegisterRequest? asked = null;
        string? authorization = null;
        core.Registry = (request, context) =>
        {
            asked = request;
            authorization = context.RequestHeaders.GetValue("authorization");
            return Task.FromResult(new RegisterResponse());
        };
        files.Environment[ServeSettings.CoreAddressVariable] = $"localhost:{core.Port}";
        files.Environment[ServeSettings.CoreCaVariable] = files.Certificates("stand-in-ca.pem", [.. core.Authorities]);

        await files.Load().Registry.RegisterAsync(TestContext.Current.CancellationToken);

        Assert.Equal("audience", asked!.Target);
        Assert.Equal(LedgerScopes.All.Select(scope => scope.Name), asked.Scopes.Select(scope => scope.Name));
        Assert.Equal($"Secret {files.Secret}", authorization);
    }

    [Theory]
    [InlineData(UnixFileMode.UserRead, "")]
    [InlineData(UnixFileMode.UserRead, "\n")]
    [InlineData(UnixFileMode.UserRead | UnixFileMode.UserWrite, "\n")]
    public void A_secret_file_of_its_owner_alone_is_taken(UnixFileMode mode, string end)
    {
        var path = files.Private("other.secret", files.Secret + end);
        File.SetUnixFileMode(path, mode);
        files.Environment[ServeSettings.CoreSecretFileVariable] = path;

        Assert.NotNull(files.Load().Registry);
    }

    [Theory]
    [InlineData(UnixFileMode.GroupRead)]
    [InlineData(UnixFileMode.GroupWrite)]
    [InlineData(UnixFileMode.OtherRead)]
    public void A_secret_that_is_not_its_owners_alone_is_refused(UnixFileMode extra)
    {
        File.SetUnixFileMode(files.Environment[ServeSettings.CoreSecretFileVariable]!, UnixFileMode.UserRead | extra);

        Refused(3, "refused (secret)", ServeSettings.CoreSecretFileVariable, OperatorDocsTests.ExposedFileRefusal, "mode 600 or 400", "set the owner and mode");
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("short", "")]
    [InlineData(null, "=")]
    [InlineData(null, "\r\n")]
    [InlineData(null, "\n\n")]
    [InlineData(null, " ")]
    public void A_file_that_holds_no_secret_is_a_configuration_error_that_does_not_show_it(string? content, string end)
    {
        files.Environment[ServeSettings.CoreSecretFileVariable] = files.Private("other.secret", (content ?? files.Secret) + end);

        Assert.False(ServeSettings.TryLoad(files.Environment, false, out _, out var code, out var problem));

        Assert.Equal(2, code);
        Assert.Contains($"{ServeSettings.CoreSecretFileVariable} must hold a secret", problem, StringComparison.Ordinal);
        Assert.DoesNotContain(files.Secret, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 5_000)]
    [InlineData("", 5_000)]
    [InlineData("1", 1)]
    [InlineData("10000", 10_000)]
    public void The_rows_of_a_trial_balance_have_a_default_and_can_be_set(string? value, int expected)
    {
        files.Environment[ServeSettings.MaxTrialBalanceRowsVariable] = value;

        Assert.Equal(expected, files.Load().MaxTrialBalanceRows);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10001")]
    [InlineData("-1")]
    [InlineData("5,000")]
    [InlineData("many")]
    public void Rows_of_a_trial_balance_that_cannot_be_used_stop_the_start(string value)
    {
        files.Environment[ServeSettings.MaxTrialBalanceRowsVariable] = value;

        Refused(2, ServeSettings.MaxTrialBalanceRowsVariable);
    }

    [Theory]
    [InlineData(null, 1_000)]
    [InlineData("1", 1)]
    [InlineData("10000", 10_000)]
    public void The_size_of_a_page_has_a_default_and_can_be_set(string? value, int expected)
    {
        files.Environment[ServeSettings.MaxPageSizeVariable] = value;

        Assert.Equal(expected, files.Load().MaxPageSize);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("10001")]
    public void A_page_size_that_cannot_be_used_stops_the_start(string value)
    {
        files.Environment[ServeSettings.MaxPageSizeVariable] = value;

        Refused(2, ServeSettings.MaxPageSizeVariable);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(" ", "")]
    [InlineData("closing", "closing")]
    [InlineData("closing, year-end,closing", "closing year-end")]
    public void The_callers_that_may_lock_are_none_unless_named(string? value, string expected)
    {
        files.Environment[ServeSettings.LockCallersVariable] = value;

        Assert.Equal(expected, string.Join(' ', files.Load().LockCallers.Names.Order(StringComparer.Ordinal)));
    }

    [Theory]
    [InlineData(",")]
    [InlineData("closing,")]
    [InlineData("closing,,year-end")]
    [InlineData("year end")]
    [InlineData("cl\u00f6sing")]
    public void A_list_of_lock_callers_with_an_empty_or_malformed_name_stops_the_start(string value)
    {
        files.Environment[ServeSettings.LockCallersVariable] = value;

        Refused(2, ServeSettings.LockCallersVariable);
    }

    [Fact]
    public void The_limits_have_defaults_that_fit_together()
    {
        var settings = files.Load();

        Assert.Equal(new CallBounds(40, 20, 10), settings.Calls);
        Assert.Equal(50, settings.MaxDatabaseConnections);
    }

    [Fact]
    public void The_limits_on_calls_and_connections_can_be_set_up_to_each_other()
    {
        files.Environment[ServeSettings.MaxCallsVariable] = "10000";
        files.Environment[ServeSettings.MaxCallerCallsVariable] = "10000";
        files.Environment[ServeSettings.MaxTenantCallsVariable] = "1";
        files.Environment[ServeSettings.MaxDatabaseConnectionsVariable] = "10000";

        var settings = files.Load();

        Assert.Equal(new CallBounds(10_000, 10_000, 1), settings.Calls);
        Assert.Equal(10_000, settings.MaxDatabaseConnections);
    }

    [Theory]
    [InlineData(ServeSettings.MaxCallsVariable, "0")]
    [InlineData(ServeSettings.MaxCallerCallsVariable, "10001")]
    [InlineData(ServeSettings.MaxTenantCallsVariable, "many")]
    [InlineData(ServeSettings.MaxDatabaseConnectionsVariable, "-1")]
    [InlineData(ServeSettings.MaxCallsVariable, "10001")]
    [InlineData(ServeSettings.MaxTenantCallsVariable, "10001")]
    [InlineData(ServeSettings.MaxDatabaseConnectionsVariable, "10001")]
    public void A_limit_that_is_not_a_count_stops_the_start(string variable, string value)
    {
        files.Environment[variable] = value;

        Refused(2, variable);
    }

    [Theory]
    [InlineData(ServeSettings.MaxCallsVariable, "51", ServeSettings.MaxDatabaseConnectionsVariable)]
    [InlineData(ServeSettings.MaxDatabaseConnectionsVariable, "39", ServeSettings.MaxCallsVariable)]
    [InlineData(ServeSettings.MaxCallerCallsVariable, "41", ServeSettings.MaxCallsVariable)]
    [InlineData(ServeSettings.MaxTenantCallsVariable, "41", ServeSettings.MaxCallsVariable)]
    [InlineData(ServeSettings.MaxCallsVariable, "19", ServeSettings.MaxCallerCallsVariable)]
    public void Limits_that_do_not_fit_together_stop_the_start(string variable, string value, string other)
    {
        files.Environment[variable] = value;

        Refused(2, variable, other);
    }

    [Fact]
    public void More_connections_kept_open_than_the_most_allowed_stop_the_start()
    {
        files.Environment[SchemaLockRequest.ConnectionVariable] += ";Minimum Pool Size=51";

        Refused(2, "Minimum Pool Size", ServeSettings.MaxDatabaseConnectionsVariable);
    }

    [Fact]
    public void Every_variable_that_is_not_set_is_named()
    {
        files.Environment.Clear();

        Refused(2, [.. ServeSettings.Variables]);
    }

    [Theory]
    [InlineData(ServeSettings.ListenVariable, "127.0.0.1")]
    [InlineData(ServeSettings.ListenVariable, "localhost:8443")]
    [InlineData(ServeSettings.ListenVariable, "::1")]
    [InlineData(ServeSettings.ListenVariable, "127.0.0.1:65536")]
    [InlineData(ServeSettings.CoreAddressVariable, "core.example")]
    [InlineData(ServeSettings.CoreAddressVariable, "core.example:0")]
    [InlineData(ServeSettings.CoreAddressVariable, "core.example:65536")]
    [InlineData(ServeSettings.CoreAddressVariable, "::1:8443")]
    [InlineData(ServeSettings.CoreAddressVariable, "https://core.example:8443")]
    [InlineData(SchemaLockRequest.ConnectionVariable, "Host=db;Password=x")]
    [InlineData(ServeSettings.ServerCaVariable, "/nowhere/ca.pem")]
    [InlineData(ServeSettings.CertificateVariable, "/nowhere/server.pem")]
    [InlineData(ServeSettings.KeyVariable, "/nowhere/server.key")]
    [InlineData(ServeSettings.CoreSecretFileVariable, "/nowhere/registrar.secret")]
    public void A_value_that_cannot_be_used_is_a_configuration_error(string variable, string value)
    {
        files.Environment[variable] = value;

        Refused(2, variable);
    }

    [Theory]
    [InlineData(ServeSettings.CoreIssuerVariable, ServeSettings.TargetNameVariable)]
    [InlineData(ServeSettings.TargetNameVariable, ServeSettings.CoreIssuerVariable)]
    public void A_name_that_is_not_an_identity_is_the_only_one_named(string variable, string other)
    {
        files.Environment[variable] = "two words";

        Assert.False(ServeSettings.TryLoad(files.Environment, false, out _, out var code, out var problem));
        Assert.Equal(2, code);
        Assert.Contains(variable, problem, StringComparison.Ordinal);
        Assert.DoesNotContain(other, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[::]:8443")]
    [InlineData("0.0.0.0:8443")]
    public void An_address_of_either_family_is_listened_on(string value)
    {
        files.Environment[ServeSettings.ListenVariable] = value;
        files.Environment[ServeSettings.CoreAddressVariable] = "[::1]:8443";

        Assert.Equal(value, files.Load().Listen.ToString());
    }

    [Fact]
    public void A_file_without_a_certificate_is_a_configuration_error()
    {
        files.Environment[ServeSettings.CallerCaVariable] = files.Write("empty.pem", "nothing");

        Refused(2, ServeSettings.CallerCaVariable, "no PEM certificate");
    }

    [Theory]
    [InlineData(UnixFileMode.GroupRead)]
    [InlineData(UnixFileMode.GroupWrite)]
    [InlineData(UnixFileMode.OtherRead)]
    [InlineData(UnixFileMode.OtherExecute)]
    public void A_key_that_is_not_its_owners_alone_is_refused(UnixFileMode extra)
    {
        var key = files.Environment[ServeSettings.KeyVariable]!;
        File.SetUnixFileMode(key, UnixFileMode.UserRead | extra);

        Refused(3, "refused (key)", OperatorDocsTests.ExposedFileRefusal, "mode 600 or 400", "set the owner and mode");
    }

    [Theory]
    [InlineData(ServeSettings.ServerCaVariable, UnixFileMode.GroupWrite)]
    [InlineData(ServeSettings.CallerCaVariable, UnixFileMode.OtherWrite)]
    [InlineData(ServeSettings.CoreCaVariable, UnixFileMode.GroupWrite)]
    public void An_authority_file_that_others_can_write_is_refused(string variable, UnixFileMode extra)
    {
        var path = files.Environment[variable]!;
        File.SetUnixFileMode(path, File.GetUnixFileMode(path) | extra);

        Refused(3, "refused (certificate)", variable, "chmod go-w");
    }

    [Fact]
    public void A_key_behind_a_link_is_judged_by_the_file_it_leads_to()
    {
        var key = files.Environment[ServeSettings.KeyVariable]!;
        var link = key + ".link";
        File.CreateSymbolicLink(link, key);
        files.Environment[ServeSettings.KeyVariable] = link;

        Assert.NotNull(files.Load());
    }

    [Fact]
    public void A_key_file_that_holds_no_key_is_refused()
    {
        var key = files.Environment[ServeSettings.KeyVariable]!;
        File.WriteAllText(key, "nothing");

        Refused(3, "refused (key)", "first certificate");
    }

    [Fact]
    public void A_key_of_another_certificate_is_refused()
    {
        files.Environment[ServeSettings.KeyVariable] = files.Key("other.key", files.ServerAuthority.Listener());

        Refused(3, "refused (key)", ServeSettings.CertificateVariable);
    }

    [Theory]
    [InlineData(ServeSettings.CallerCaVariable, ServeSettings.ServerCaVariable)]
    [InlineData(ServeSettings.CoreCaVariable, ServeSettings.ServerCaVariable)]
    [InlineData(ServeSettings.CoreCaVariable, ServeSettings.CallerCaVariable)]
    public void The_same_authority_in_two_files_is_refused(string variable, string other)
    {
        files.Environment[variable] = files.Environment[other];

        Refused(3, "refused (certificate)", variable, other);
    }

    [Fact]
    public void An_authority_issued_by_one_in_another_file_is_refused()
    {
        files.Environment[ServeSettings.CallerCaVariable] =
            files.Certificates("below.pem", files.ServerAuthority.Intermediate().Certificate);

        Refused(3, $"{ServeSettings.CallerCaVariable} holds", $"one in {ServeSettings.ServerCaVariable}");
    }

    [Fact]
    public void An_intermediate_that_issued_one_in_another_file_is_refused()
    {
        var intermediate = files.CallerAuthority.Intermediate();
        files.Environment[ServeSettings.CoreCaVariable] =
            files.Certificates("lowest.pem", intermediate.Intermediate().Certificate);
        files.Environment[ServeSettings.CallerCaVariable] =
            files.Certificates("middle.pem", intermediate.Certificate);

        Refused(3, $"{ServeSettings.CoreCaVariable} holds", $"one in {ServeSettings.CallerCaVariable}");
    }

    [Fact]
    public void An_authority_with_the_name_of_another_is_not_taken_for_it()
    {
        var intermediate = TestCertificate.Root(name: "ca").Intermediate();
        files.Environment[ServeSettings.CallerCaVariable] =
            files.Certificates("below.pem", intermediate.Certificate);
        files.Environment[ServeSettings.CoreCaVariable] =
            files.Certificates("namesake.pem", TestCertificate.Root(name: "ca").Certificate);

        Assert.NotNull(files.Load());
    }

    [Fact]
    public void A_server_certificate_of_another_authority_is_refused()
    {
        files.Serve(files.CallerAuthority.Listener());

        Refused(3, "refused (certificate)", ServeSettings.CertificateVariable, "UntrustedChain");
    }

    [Fact]
    public void A_server_certificate_may_come_with_its_intermediate()
    {
        var intermediate = files.ServerAuthority.Intermediate();
        files.Serve(intermediate.Listener(endsInDays: 90), intermediate);

        Assert.NotNull(files.Load());
    }

    [Theory]
    [InlineData(TestCertificate.Client, 0, "WrongUsage")]
    [InlineData(TestCertificate.Server, -5, "OutsideValidity")]
    public void A_server_certificate_that_breaks_the_rules_is_refused(string usage, int shiftedByDays, string reason)
    {
        files.Serve(files.ServerAuthority.Listener(usage: usage, shiftedByDays: shiftedByDays));

        Refused(3, "refused (certificate)", ServeSettings.CertificateVariable, reason);
    }

    [Fact]
    public void Every_certificate_of_every_file_is_kept_for_the_expiry_check()
    {
        var issuer = files.ServerAuthority.Intermediate();
        var server = issuer.Listener(endsInDays: 7);
        files.Serve(server, issuer);
        var otherCallers = TestCertificate.Root();
        files.Environment[ServeSettings.CallerCaVariable] = files.Certificates(
            "callers.pem", files.CallerAuthority.Certificate, otherCallers.Certificate);
        var core = TestCertificate.Root();
        files.Environment[ServeSettings.CoreCaVariable] = files.Certificates("core.pem", core.Certificate);

        var settings = files.Load();

        Assert.Equal(
            [
                Loaded(ServeSettings.ServerCaVariable, files.ServerAuthority.Certificate),
                Loaded(ServeSettings.CallerCaVariable, files.CallerAuthority.Certificate),
                Loaded(ServeSettings.CallerCaVariable, otherCallers.Certificate),
                Loaded(ServeSettings.CoreCaVariable, core.Certificate),
                Loaded(ServeSettings.CertificateVariable, server.Certificate),
                Loaded(ServeSettings.CertificateVariable, issuer.Certificate),
            ],
            settings.Certificates);
    }

    private static LoadedCertificate Loaded(string variable, X509Certificate2 certificate) =>
        new(variable, certificate.Subject, certificate.NotAfter.ToUniversalTime());
}
