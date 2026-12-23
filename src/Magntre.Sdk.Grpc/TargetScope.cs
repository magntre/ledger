namespace Magntre.Sdk.Grpc;

public sealed record TargetScope(string Name, IReadOnlyList<string> Methods);
