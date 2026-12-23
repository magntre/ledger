namespace Magntre.Sdk.Tokens.Tests;

internal sealed class Draw : Random
{
    public double Value { get; set; }

    public override double NextDouble() => Value;
}
