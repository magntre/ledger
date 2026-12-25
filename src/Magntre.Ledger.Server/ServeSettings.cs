using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Magntre.Ledger.Persistence;
using Magntre.Sdk.Grpc;
using Magntre.Sdk.Tokens;
using Npgsql;

namespace Magntre.Ledger.Server;

internal sealed record ServeSettings(
    SchemaLockRequest Database,
    IPEndPoint Listen,
    TlsServerProfile Tls,
    TokenVerifier Verifier,
    CoreKeyClient Core,
    CoreRegistryClient Registry,
    string CoreAddress,
    string Issuer,
    string TargetName,
    DateTime CertificateEnds,
    IReadOnlyList<LoadedCertificate> Certificates,
    int MaxTrialBalanceRows,
    int MaxPageSize,
    CallBounds Calls,
    int MaxDatabaseConnections,
    LockCallers LockCallers)
{
    public const string ListenVariable = "MAGNTRE_LISTEN";
    public const string CertificateVariable = "MAGNTRE_TLS_CERTIFICATE";
    public const string KeyVariable = "MAGNTRE_TLS_KEY";
    public const string ServerCaVariable = "MAGNTRE_TLS_SERVER_CA";
    public const string CallerCaVariable = "MAGNTRE_TLS_CALLER_CA";
    public const string CoreAddressVariable = "MAGNTRE_CORE_ADDRESS";
    public const string CoreCaVariable = "MAGNTRE_CORE_CA";
    public const string CoreSecretFileVariable = "MAGNTRE_CORE_SECRET_FILE";
    public const string CoreIssuerVariable = "MAGNTRE_CORE_ISSUER";
    public const string TargetNameVariable = "MAGNTRE_TARGET_NAME";
    public const string MaxTrialBalanceRowsVariable = "MAGNTRE_MAX_TRIAL_BALANCE_ROWS";
    public const string MaxPageSizeVariable = "MAGNTRE_MAX_PAGE_SIZE";
    public const string MaxCallsVariable = "MAGNTRE_MAX_CALLS";
    public const string MaxCallerCallsVariable = "MAGNTRE_MAX_CALLER_CALLS";
    public const string MaxTenantCallsVariable = "MAGNTRE_MAX_TENANT_CALLS";
    public const string MaxDatabaseConnectionsVariable = "MAGNTRE_MAX_DATABASE_CONNECTIONS";
    public const string LockCallersVariable = "MAGNTRE_LOCK_CALLERS";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode WritableByOthers = UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;

    public static readonly IReadOnlyList<string> Variables =
    [
        SchemaLockRequest.ConnectionVariable,
        ListenVariable,
        CertificateVariable,
        KeyVariable,
        ServerCaVariable,
        CallerCaVariable,
        CoreAddressVariable,
        CoreCaVariable,
        CoreSecretFileVariable,
        CoreIssuerVariable,
        TargetNameVariable,
    ];

    public static bool TryLoad(
        IReadOnlyDictionary<string, string?> environment,
        bool allowInsecure,
        [NotNullWhen(true)] out ServeSettings? settings,
        out int code,
        [NotNullWhen(false)] out string? problem)
    {
        try
        {
            settings = Load(environment, allowInsecure);
            code = CommandLine.Done;
            problem = null;
            return true;
        }
        catch (Rejection rejection)
        {
            settings = null;
            code = rejection.Code;
            problem = rejection.Message;
            return false;
        }
    }

    public static bool TryLoadStatus(
        IReadOnlyDictionary<string, string?> environment,
        [NotNullWhen(true)] out StatusRequest? request,
        [NotNullWhen(false)] out string? problem)
    {
        try
        {
            var missing = new[] { ListenVariable, CertificateVariable }
                .Where(name => string.IsNullOrWhiteSpace(environment.GetValueOrDefault(name)))
                .ToList();
            if (missing.Count > 0)
            {
                throw Misconfigured($"not set: {string.Join(", ", missing)}.");
            }

            var listen = ParseListen(environment[ListenVariable]!);
            var chain = ReadCertificates(CertificateVariable, Read(CertificateVariable, environment[CertificateVariable]!), []);
            request = new(listen, chain[0]);
            problem = null;
            return true;
        }
        catch (Rejection rejection)
        {
            request = null;
            problem = rejection.Message;
            return false;
        }
    }

    private static ServeSettings Load(IReadOnlyDictionary<string, string?> environment, bool allowInsecure)
    {
        var missing = Variables.Where(name => string.IsNullOrWhiteSpace(environment.GetValueOrDefault(name))).ToList();
        if (missing.Count > 0)
        {
            throw Misconfigured($"not set: {string.Join(", ", missing)}.");
        }

        string Value(string name) => environment[name]!;

        if (!SchemaLockRequest.TryParse(Value(SchemaLockRequest.ConnectionVariable), allowInsecure, out var database, out var problem))
        {
            throw Misconfigured(problem);
        }

        var listen = ParseListen(Value(ListenVariable));
        var trialBalanceRows = Count(
            environment,
            MaxTrialBalanceRowsVariable,
            ReadLimits.DefaultTrialBalanceRows,
            ReadLimits.LargestTrialBalanceRows);
        var pageSize = Count(environment, MaxPageSizeVariable, ReadLimits.DefaultPageSize, ReadLimits.LargestPageSize);
        var (calls, connections) = Capacity(environment, database.ConnectionString);
        var lockCallers = LockCallers.Parse(environment.GetValueOrDefault(LockCallersVariable))
            ?? throw Misconfigured(string.Create(
                CultureInfo.InvariantCulture,
                $"{LockCallersVariable} must be caller names separated by commas, each 1 to {CallerName.MaxLength} visible ASCII characters."));
        var issuer = Value(CoreIssuerVariable);
        var targetName = Value(TargetNameVariable);
        TokenVerifier verifier;
        try
        {
            verifier = new TokenVerifier(issuer, targetName, TimeProvider.System);
        }
        catch (ArgumentException failure)
        {
            var rejected = failure.ParamName == "issuer" ? CoreIssuerVariable : TargetNameVariable;
            throw Misconfigured($"{rejected} must be 1 to 128 printable ASCII characters without spaces.");
        }

        var loaded = new List<LoadedCertificate>();
        var serverAuthorities = Authorities(ServerCaVariable, Value(ServerCaVariable), loaded);
        var callerAuthorities = Authorities(CallerCaVariable, Value(CallerCaVariable), loaded);
        var coreAuthorities = Authorities(CoreCaVariable, Value(CoreCaVariable), loaded);
        RequireSeparate(
            (ServerCaVariable, serverAuthorities),
            (CallerCaVariable, callerAuthorities),
            (CoreCaVariable, coreAuthorities));

        var serverPem = Read(CertificateVariable, Value(CertificateVariable));
        var chain = ReadCertificates(CertificateVariable, serverPem, loaded);
        var certificate = WithKey(serverPem, Value(KeyVariable));
        TlsServerProfile tls;
        try
        {
            tls = new TlsServerProfile(certificate, serverAuthorities, callerAuthorities, [.. chain.Skip(1)]);
        }
        catch (ArgumentException refusal)
        {
            throw Refused("certificate", $"{CertificateVariable}: {refusal.Message}");
        }

        var secret = Secret(Value(CoreSecretFileVariable));
        var coreAddress = Value(CoreAddressVariable);
        var (keys, registry) = CoreClients(coreAddress, coreAuthorities, secret, targetName);
        return new ServeSettings(
            database,
            listen,
            tls,
            verifier,
            keys,
            registry,
            coreAddress,
            issuer,
            targetName,
            certificate.NotAfter.ToUniversalTime(),
            loaded,
            trialBalanceRows,
            pageSize,
            calls,
            connections,
            lockCallers);
    }

    private static (CallBounds Calls, int Connections) Capacity(
        IReadOnlyDictionary<string, string?> environment,
        string connectionString)
    {
        var calls = new CallBounds(
            Count(environment, MaxCallsVariable, CallBounds.DefaultServer, CallBounds.Largest),
            Count(environment, MaxCallerCallsVariable, CallBounds.DefaultCaller, CallBounds.Largest),
            Count(environment, MaxTenantCallsVariable, CallBounds.DefaultTenant, CallBounds.Largest));
        var connections = Count(
            environment,
            MaxDatabaseConnectionsVariable,
            ServeHost.DefaultDatabaseConnections,
            ServeHost.LargestDatabaseConnections);

        RequireAtMost(MaxCallerCallsVariable, calls.Caller, MaxCallsVariable, calls.Server);
        RequireAtMost(MaxTenantCallsVariable, calls.Tenant, MaxCallsVariable, calls.Server);
        RequireAtMost(MaxCallsVariable, calls.Server, MaxDatabaseConnectionsVariable, connections);
        RequireAtMost(
            $"the Minimum Pool Size of {SchemaLockRequest.ConnectionVariable}",
            new NpgsqlConnectionStringBuilder(connectionString).MinPoolSize,
            MaxDatabaseConnectionsVariable,
            connections);
        return (calls, connections);
    }

    private static void RequireAtMost(string name, int value, string bound, int most)
    {
        if (value > most)
        {
            throw Misconfigured(string.Create(
                CultureInfo.InvariantCulture, $"{name} is {value}, more than {bound}, which is {most}. A value that is not set has its default."));
        }
    }

    private static int Count(IReadOnlyDictionary<string, string?> environment, string variable, int unset, int largest)
    {
        var value = environment.GetValueOrDefault(variable);
        if (string.IsNullOrWhiteSpace(value))
        {
            return unset;
        }

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count >= 1 && count <= largest
            ? count
            : throw Misconfigured(string.Create(CultureInfo.InvariantCulture, $"{variable} must be a whole number from 1 to {largest}."));
    }

    private static IPEndPoint ParseListen(string value) =>
        IPEndPoint.TryParse(value, out var endpoint)
        && value.EndsWith(string.Create(CultureInfo.InvariantCulture, $":{endpoint.Port}"), StringComparison.Ordinal)
        && (endpoint.AddressFamily == AddressFamily.InterNetwork || value.StartsWith('['))
            ? endpoint
            : throw Misconfigured($"{ListenVariable} must be an IP address and a port, such as 0.0.0.0:8443 or [::]:8443.");

    private static (CoreKeyClient Keys, CoreRegistryClient Registry) CoreClients(
        string address,
        X509Certificate2Collection authorities,
        CallerSecret secret,
        string targetName)
    {
        var colon = address.LastIndexOf(':');
        if (colon > 0 && int.TryParse(address.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port))
        {
            var host = address[..colon];
            var bracketed = host is ['[', .., ']'];
            if (bracketed || !host.Contains(':', StringComparison.Ordinal))
            {
                try
                {
                    var name = bracketed ? host[1..^1] : host;
                    return (
                        new CoreKeyClient(name, port, authorities),
                        new CoreRegistryClient(name, port, authorities, secret, targetName, LedgerScopes.All));
                }
                catch (ArgumentException)
                {
                }
            }
        }

        throw Misconfigured($"{CoreAddressVariable} must be a host and a port, such as core.example:8443.");
    }

    private static CallerSecret Secret(string path)
    {
        var text = Read(
            CoreSecretFileVariable,
            path,
            ~OwnerOnly,
            () => Refused("secret", $"the file of {CoreSecretFileVariable} gives its group or others a permission. Leave it to its owner only (mode 600 or 400); for a mounted secret, set the owner and mode of the mounted file."));
        return CallerSecret.TryParse(text, out var secret)
            ? secret
            : throw Misconfigured($"{CoreSecretFileVariable} must hold a secret as the core's operator page makes one: 43 characters of base64url, with at most one newline after them.");
    }

    private static X509Certificate2Collection Authorities(string variable, string path, List<LoadedCertificate> loaded) =>
        ReadCertificates(
            variable,
            Read(
                variable,
                path,
                WritableByOthers,
                () => Refused("certificate", $"the file of {variable} can be written by its group or others, who could add an authority to it. Remove that permission (chmod go-w).")),
            loaded);

    private static X509Certificate2Collection ReadCertificates(string variable, string pem, List<LoadedCertificate> loaded)
    {
        var certificates = new X509Certificate2Collection();
        try
        {
            certificates.ImportFromPem(pem);
        }
        catch (CryptographicException failure)
        {
            throw Misconfigured($"{variable} cannot be read: {failure.Message}");
        }

        if (certificates.Count == 0)
        {
            throw Misconfigured($"{variable} holds no PEM certificate.");
        }

        loaded.AddRange(certificates.Select(certificate =>
            new LoadedCertificate(variable, certificate.Subject, certificate.NotAfter.ToUniversalTime())));
        return certificates;
    }

    private static string Read(string variable, string path, UnixFileMode forbidden = UnixFileMode.None, Func<Rejection>? refusal = null)
    {
        try
        {
            using var handle = File.OpenHandle(path);
            if (refusal is not null && (File.GetUnixFileMode(handle) & forbidden) != 0)
            {
                throw refusal();
            }

            using var reader = new StreamReader(new FileStream(handle, FileAccess.Read));
            return reader.ReadToEnd();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            throw Misconfigured($"{variable} cannot be read: {failure.Message}");
        }
    }

    private static X509Certificate2 WithKey(string certificate, string keyPath)
    {
        var key = Read(
            KeyVariable,
            keyPath,
            ~OwnerOnly,
            () => Refused("key", $"the file of {KeyVariable} gives its group or others a permission. Leave it to its owner only (mode 600 or 400); for a mounted secret, set the owner and mode of the mounted file."));
        try
        {
            return X509Certificate2.CreateFromPem(certificate, key);
        }
        catch (Exception failure) when (failure is CryptographicException or ArgumentException)
        {
            throw Refused("key", $"{KeyVariable} must be the private key of the first certificate of {CertificateVariable}, in PEM and not encrypted: {failure.Message}");
        }
    }

    private static void RequireSeparate(params (string Variable, X509Certificate2Collection Certificates)[] files)
    {
        foreach (var (variable, certificates) in files)
        {
            foreach (var (other, authorities) in files.Where(file => file.Variable != variable))
            {
                if (certificates.Any(certificate => authorities.Any(authority => IsOrIsIssuedBy(certificate, authority))))
                {
                    throw Refused("certificate", $"{variable} holds a certificate that is, or is issued by, one in {other}. The platform keeps separate certificate authorities for server certificates, callers and the core.");
                }
            }
        }
    }

    private static bool IsOrIsIssuedBy(X509Certificate2 certificate, X509Certificate2 authority)
    {
        if (certificate.RawDataMemory.Span.SequenceEqual(authority.RawDataMemory.Span))
        {
            return true;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(authority);
        chain.ChainPolicy.ExtraStore.Add(authority);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.Build(certificate);
        return chain.ChainElements is [var leaf, var issuer, ..]
            && issuer.Certificate.RawDataMemory.Span.SequenceEqual(authority.RawDataMemory.Span)
            && leaf.ChainElementStatus.All(status => status.Status != X509ChainStatusFlags.NotSignatureValid);
    }

    private static Rejection Misconfigured(string problem) => new(CommandLine.Usage, problem);

    private static Rejection Refused(string kind, string reason) => new(CommandLine.Refused, $"refused ({kind}): {reason}");

    private sealed class Rejection(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }
}
