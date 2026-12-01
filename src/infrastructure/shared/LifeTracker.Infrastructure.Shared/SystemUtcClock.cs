using LifeTracker.Application.Abstractions;

namespace LifeTracker.Infrastructure.Shared;

public sealed class SystemUtcClock : IUtcClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
