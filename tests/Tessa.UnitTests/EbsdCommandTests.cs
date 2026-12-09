using Tessa.Cli;
using Tessa.Cli.Commands;
using Tessa.Geometry;

namespace Tessa.UnitTests;

public sealed class EbsdCommandTests
{
    [Fact]
    public void PlaneDefaultsToTheMiddleZSection()
    {
        var plane = EbsdCommand.Plane(ArgParser.Parse([]));
        Assert.Equal(new SectionPlane(new Vec3(0, 0, 1), 0.5), plane);
        Assert.Equal(new SectionPlane(new Vec3(1, 0, 0), 0.25), EbsdCommand.Plane(ArgParser.Parse(["--plane", "x", "--offset", "0.25"])));
    }

    [Fact]
    public void ObliquePlanesGoThroughTheCentreByDefault()
    {
        var plane = EbsdCommand.Plane(ArgParser.Parse(["--normal", "1 1 0"]));
        Assert.Equal(1 / Math.Sqrt(2), plane.Normal.X, 15);
        Assert.Equal(Math.Sqrt(2) / 2, plane.Offset, 15);
    }

    [Theory]
    [InlineData("--plane", "w")]
    [InlineData("--offset", "1.5")]
    [InlineData("--normal", "1 2")]
    public void BadPlanesAreRejected(string flag, string value) =>
        Assert.Throws<ArgumentException>(() => EbsdCommand.Plane(ArgParser.Parse([flag, value])));

    [Fact]
    public void UsageErrorsReturnTwo()
    {
        Assert.Equal(2, CliApp.Run(["ebsd"]));
        Assert.Equal(0, CliApp.Run(["ebsd", "--help"]));
        Assert.Equal(2, CliApp.Run(["ebsd", "no-such-run", "--grid", "hex", "--format", "ctf"]));
        Assert.Equal(2, CliApp.Run(["ebsd", "no-such-run", "--format", "png"]));
    }
}
