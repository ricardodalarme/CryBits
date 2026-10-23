using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Tests.Models;

/// <summary>Verifies that persistence failures are stable codes carried by result values.</summary>
public sealed class PersistenceErrorsTests
{
    /// <summary>The published codes are stable and namespaced to persistence.</summary>
    [Fact]
    public void Codes_are_stable()
    {
        Assert.Equal("persistence.not_found", PersistenceErrors.NotFound);
        Assert.Equal("persistence.conflict", PersistenceErrors.Conflict);
        Assert.Equal("persistence.duplicate", PersistenceErrors.Duplicate);
        Assert.Equal("persistence.unavailable", PersistenceErrors.Unavailable);
        Assert.Equal("persistence.invalid_state", PersistenceErrors.InvalidState);
    }

    /// <summary>Every factory produces the matching code and keeps its detail.</summary>
    [Fact]
    public void Factories_produce_the_matching_code()
    {
        var notFound = PersistenceErrors.NotFoundError("missing");
        var conflict = PersistenceErrors.ConflictError("stale");
        var duplicate = PersistenceErrors.DuplicateError("taken");
        var unavailable = PersistenceErrors.UnavailableError("down");
        var invalid = PersistenceErrors.InvalidStateError("bad state");

        Assert.Equal(PersistenceErrors.NotFound, notFound.Code);
        Assert.Equal("missing", notFound.Message);
        Assert.Equal(PersistenceErrors.Conflict, conflict.Code);
        Assert.Equal(PersistenceErrors.Duplicate, duplicate.Code);
        Assert.Equal(PersistenceErrors.Unavailable, unavailable.Code);
        Assert.Equal(PersistenceErrors.InvalidState, invalid.Code);
    }

    /// <summary>A failed value result exposes the error and refuses to produce a value.</summary>
    [Fact]
    public void Failed_value_result_exposes_only_the_error()
    {
        Result<CharacterRecord> result =
            Result<CharacterRecord>.Fail(PersistenceErrors.NotFoundError("no character"));

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
        Assert.Equal(PersistenceErrors.NotFound, result.Error.Code);
        Assert.Throws<InvalidOperationException>(() => _ = result.Value);
        Assert.Equal(result, Result<CharacterRecord>.Fail(PersistenceErrors.NotFoundError("no character")));
        Assert.NotEqual(result, Result<CharacterRecord>.Fail(PersistenceErrors.ConflictError("stale")));
    }

    /// <summary>A failed unit result exposes the error and never reads as success.</summary>
    [Fact]
    public void Failed_unit_result_exposes_the_error()
    {
        Result result = Result.Fail(PersistenceErrors.UnavailableError("offline"));

        Assert.True(result.IsFailure);
        Assert.False(result.IsSuccess);
        Assert.Equal(PersistenceErrors.Unavailable, result.Error.Code);
        Assert.True(Result.Ok().IsSuccess);
    }

    /// <summary>An uninitialized result is a failure so a forgotten assignment is never success.</summary>
    [Fact]
    public void Default_results_are_failures()
    {
        Result unit = default;
        Result<CharacterRecord> value = default;

        Assert.True(unit.IsFailure);
        Assert.True(value.IsFailure);
    }
}
