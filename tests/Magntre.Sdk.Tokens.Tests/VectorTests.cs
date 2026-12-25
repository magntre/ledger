using System.Buffers.Text;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Magntre.Sdk.Tokens.Tests;

public class VectorTests
{
    private static readonly Dictionary<string, JsonObject> Files =
        new[] { "token.json", "openssl.json" }.ToDictionary(name => name, Read);

    private static readonly Dictionary<string, (JsonObject File, JsonNode Case)> Cases = Files.Values
        .SelectMany(file => file["cases"]!.AsArray().Select(entry => (File: file, Case: entry!)))
        .ToDictionary(vector => (string)vector.Case["name"]!);

    public static TheoryData<string> Names => [.. Cases.Keys];

    [Fact]
    public void TheFilesAreTheVersionAndSizeThisVerifierWasWrittenFor()
    {
        Assert.All(Files.Values, file => Assert.Equal(3, (int)file["version"]!));
        Assert.Equal(240, Files["token.json"]["cases"]!.AsArray().Count);
        Assert.Equal(2, Files["openssl.json"]["cases"]!.AsArray().Count);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void TheVerifierReachesTheStatedResult(string name)
    {
        var (file, vector) = Cases[name];
        var clock = TestClock.AtSecond((long)file["now"]!);
        var keys = KeySetOf(file, vector, clock);
        var verifier = new TokenVerifier((string)file["issuer"]!, (string)file["audience"]!, clock);

        var result = verifier.Verify(
            [.. vector["authorization"]!.AsArray().Select(value => (string)value!)],
            (string)vector["method"]!,
            CallerOf(file, vector),
            keys);

        var reason = (string?)vector["reason"];
        if (reason is null or "RESTRICTED" && IsRestricted(vector))
        {
            reason = "RESTRICTION_NOT_ENFORCED";
        }

        if (reason is not null)
        {
            Assert.Equal(reason, Assert.IsType<Refused>(result, exactMatch: false).Reason.Name());
        }
        else
        {
            var claims = Json(Assert.IsType<Accepted>(result).Claims);
            Assert.True(JsonNode.DeepEquals(vector["claims"], claims), claims.ToJsonString());
        }
    }

    private static bool IsRestricted(JsonNode vector)
    {
        var header = ((string)vector["authorization"]![0]!)["Bearer ".Length..].Split('.')[0];
        return (string?)JsonNode.Parse(Base64Url.DecodeFromChars(header))!["typ"] == "magntre-restricted+jwt";
    }

    private static JsonObject Read(string name)
    {
        var directory = typeof(VectorTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "VectorsDirectory").Value!;
        return JsonNode.Parse(File.ReadAllText(Path.Combine(directory, name)))!.AsObject();
    }

    private static KeySet? KeySetOf(JsonObject file, JsonNode vector, TestClock clock)
    {
        var name = (string)vector["keySet"]!;
        var text = file["keySets"]![name]?.ToJsonString() ?? (string?)file["keySetTexts"]?[name];
        if (text is null)
        {
            return null;
        }

        var keys = KeySet.Parse(text, clock.GetTimestamp());
        clock.Elapse(TimeSpan.FromSeconds((long?)vector["keySetAge"] ?? 0));
        return keys;
    }

    private static VerifiedCaller? CallerOf(JsonObject file, JsonNode vector)
    {
        if ((string?)vector["certificate"] is not { } name)
        {
            return null;
        }

        using var certificate = CertificateNamed(file, name);
        using var authority = CertificateNamed(file, "authority");
        var caller = VerifiedCaller.Check(certificate, [authority], out var refusal);
        Assert.Null(refusal);
        return caller;
    }

    private static X509Certificate2 CertificateNamed(JsonObject file, string name) =>
        X509CertificateLoader.LoadCertificate(Base64Url.DecodeFromChars((string)file["certificates"]![name]!));

    private static JsonObject Json(TokenClaims claims)
    {
        var json = new JsonObject
        {
            ["iss"] = claims.Issuer,
            ["aud"] = claims.Audience,
            ["sub"] = claims.Subject,
            ["tenant"] = claims.Tenant,
            ["methods"] = new JsonArray([.. claims.Methods.Select(method => JsonValue.Create(method))]),
            ["iat"] = claims.IssuedAt,
            ["exp"] = claims.Expires,
            ["jti"] = claims.TokenId,
        };
        if (claims.CertificateThumbprint is { } thumbprint)
        {
            json["cnf"] = new JsonObject { ["x5t#S384"] = thumbprint };
        }

        return json;
    }
}
