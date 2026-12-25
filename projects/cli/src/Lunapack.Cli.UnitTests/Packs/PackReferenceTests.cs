using Lunapack.Cli.Packs;

namespace Lunapack.Cli.UnitTests.Packs;

public sealed class PackReferenceTests
{
    [Test]
    [Arguments("dotnet")]
    [Arguments("dotnet-sdk-10")]
    [Arguments("DotNet-SDK")]
    [Arguments("10")]
    [Arguments("dotnet@1.0.0")]
    [Arguments("dotnet@1.0")]
    [Arguments("dotnet@1.0.0-beta.1+build.5")]
    public async Task FindSyntaxError_WhenReferenceIsValid_ReturnsNull(string value)
    {
        await Assert.That(PackReference.FindSyntaxError(value)).IsNull();
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("/D")]
    [Arguments("Bad!Id")]
    [Arguments("source/pack")]
    [Arguments("source:pack")]
    [Arguments("dotnet_sdk")]
    [Arguments("dotnet.sdk")]
    [Arguments("dotnet--sdk")]
    [Arguments("dotnet-")]
    [Arguments("dotnet*")]
    [Arguments("dotnet\n")]
    [Arguments("a@b@1.0.0")]
    public async Task FindSyntaxError_WhenIdIsInvalid_NamesReference(string value)
    {
        await Assert
            .That(PackReference.FindSyntaxError(value))
            .IsEqualTo($"Invalid pack reference '{value}'.");
    }

    [Test]
    [Arguments('\u2010')]
    [Arguments('\u2013')]
    [Arguments('\u2014')]
    [Arguments('\u2015')]
    [Arguments('\u2212')]
    public async Task FindSyntaxError_WhenValueStartsWithUnicodeDash_ExplainsOptions(char dash)
    {
        await Assert
            .That(PackReference.FindSyntaxError($"{dash}dry-run"))
            .IsEqualTo(
                $"Invalid pack reference '{dash}dry-run'. Options start with '-' or '--', not with a typographic dash."
            );
    }

    [Test]
    [Arguments("latest")]
    [Arguments("^1.0.0")]
    [Arguments("[1.0.0,2.0.0)")]
    public async Task FindSyntaxError_WhenVersionIsInvalid_NamesVersion(string version)
    {
        await Assert
            .That(PackReference.FindSyntaxError($"dotnet@{version}"))
            .IsEqualTo(
                $"Invalid pack reference 'dotnet@{version}'. Version '{version}' is not a valid semantic version."
            );
    }

    [Test]
    [Arguments("dotnet@")]
    [Arguments("@1.0.0")]
    public async Task FindSyntaxError_WhenPartIsMissing_DescribesForm(string value)
    {
        await Assert
            .That(PackReference.FindSyntaxError(value))
            .IsEqualTo($"Pack reference '{value}' must use the form id@version.");
    }
}
