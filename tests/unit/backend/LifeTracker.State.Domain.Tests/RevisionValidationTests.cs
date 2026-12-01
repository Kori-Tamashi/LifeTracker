using LifeTracker.State.Domain;
using Xunit;

namespace LifeTracker.State.Domain.Tests;

public sealed class RevisionValidationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void InvalidIdentityRevisionOrEnumsCannotBecomeState(int invalid)
    {
        var profile = invalid == 0 ? Guid.Empty : Guid.NewGuid();
        var identity = invalid == 1 ? Guid.Empty : Guid.NewGuid();
        Assert.ThrowsAny<ArgumentException>(() => new AssessmentRevision(profile, identity, invalid == 2 ? 0 : 1,
            invalid == 3 ? (StateMetric)99 : StateMetric.Energy, new(5), DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch,
            invalid == 4 ? (AssessmentSource)99 : AssessmentSource.SelfReport,
            invalid == 5 ? (AssessmentStatus)99 : AssessmentStatus.Accepted));
    }
}
