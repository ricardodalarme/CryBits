using CryBits.Core.Results;

namespace CryBits.Core.Tests.Results;

public sealed class ResultTests
{
    private static readonly Error Missing = new("content.item.missing", "The item does not exist.");

    [Fact]
    public void Ok_IsSuccess()
    {
        var result = Result.Ok();

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
    }

    [Fact]
    public void Fail_CarriesTheError()
    {
        var result = Result.Fail(Missing);

        Assert.False(result.IsSuccess);
        Assert.True(result.IsFailure);
        Assert.Equal(Missing, result.Error);
        Assert.Equal("content.item.missing", result.Error.Code);
    }

    [Fact]
    public void Error_OnSuccessThrows()
    {
        var result = Result.Ok();

        var exception = Assert.Throws<InvalidOperationException>(() => _ = result.Error);
        Assert.Contains("no error", exception.Message);
    }

    [Fact]
    public void Default_IsFailure()
    {
        var result = default(Result);

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void Equality_ComparesTheOutcomeAndTheError()
    {
        Assert.True(Result.Ok() == Result.Ok());
        Assert.False(Result.Ok() != Result.Ok());

        Assert.True(Result.Fail(Missing) == Result.Fail(Missing));
        Assert.True(Result.Fail(Missing) == Result.Fail(new Error(Missing.Code, Missing.Message)));
        Assert.False(Result.Fail(Missing) == Result.Fail(new Error("other", Missing.Message)));
        Assert.True(Result.Ok() != Result.Fail(Missing));

        Assert.Equal(Result.Ok().GetHashCode(), Result.Ok().GetHashCode());
    }

    [Fact]
    public void Fail_IsNotAnException()
    {
        for (var i = 0; i < 1000; i++)
        {
            var result = Result.Fail(new Error("validation.invalid", "Invalid input."));
            Assert.True(result.IsFailure);
        }
    }

    [Fact]
    public void Error_IsAStableValueWithEquality()
    {
        var first = new Error("code", "message");
        var second = new Error("code", "message");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, new Error("code", "other message"));
    }
}
