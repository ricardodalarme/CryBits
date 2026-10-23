using CryBits.Core.Results;

namespace CryBits.Core.Tests.Results;

public sealed class ResultOfTTests
{
    private static readonly Error Missing = new("content.item.missing", "The item does not exist.");

    [Fact]
    public void Ok_CarriesTheValue()
    {
        var result = Result<int>.Ok(42);

        Assert.True(result.IsSuccess);
        Assert.False(result.IsFailure);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Ok_AllowsNullWhenTheValueTypeAllowsIt()
    {
        var result = Result<string?>.Ok(null);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Fail_CarriesTheError()
    {
        var result = Result<int>.Fail(Missing);

        Assert.False(result.IsSuccess);
        Assert.True(result.IsFailure);
        Assert.Equal(Missing, result.Error);
    }

    [Fact]
    public void Value_OnFailureThrows()
    {
        var result = Result<int>.Fail(Missing);

        var exception = Assert.Throws<InvalidOperationException>(() => _ = result.Value);
        Assert.Contains(Missing.Code, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Value_OnAReferenceTypeFailureThrows()
    {
        // A reference-type success value defaults to null, so the failure path must throw instead of
        // silently returning null and masking the error.
        var result = Result<string>.Fail(Missing);

        var exception = Assert.Throws<InvalidOperationException>(() => _ = result.Value);
        Assert.Contains(Missing.Code, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Fail_AcceptsTheDefaultError()
    {
        var result = Result<int>.Fail(default);

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
        Assert.Equal(default(Error), result.Error);

        var exception = Assert.Throws<InvalidOperationException>(() => _ = result.Value);
        Assert.Contains("carries no value", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ok_AllowsNullForAnyReferenceType()
    {
        var result = Result<string>.Ok(null!);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
    }

    [Fact]
    public void Error_OnSuccessThrows()
    {
        var result = Result<int>.Ok(1);

        var exception = Assert.Throws<InvalidOperationException>(() => _ = result.Error);
        Assert.Contains("no error", exception.Message);
    }

    [Fact]
    public void Default_IsFailureAndNeverExposesAValue()
    {
        var result = default(Result<int>);

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
    }

    [Fact]
    public void Equality_ComparesTheOutcomeAndTheValue()
    {
        Assert.True(Result<int>.Ok(1) == Result<int>.Ok(1));
        Assert.True(Result<int>.Ok(1) != Result<int>.Ok(2));
        Assert.True(Result<int>.Fail(Missing) == Result<int>.Fail(Missing));
        Assert.True(Result<int>.Ok(1) != Result<int>.Fail(Missing));

        Assert.Equal(Result<int>.Ok(1).GetHashCode(), Result<int>.Ok(1).GetHashCode());
    }

    [Fact]
    public void Fail_IsNotAnException()
    {
        for (var i = 0; i < 1000; i++)
        {
            var result = Result<string>.Fail(new Error("validation.invalid", "Invalid input."));

            Assert.True(result.IsFailure);
        }
    }
}
