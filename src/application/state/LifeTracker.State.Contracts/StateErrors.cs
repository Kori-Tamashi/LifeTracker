namespace LifeTracker.State.Contracts;

public sealed class RevisionConflictException() : Exception("Assessment revision has changed.");
public sealed class IdempotencyConflictException() : Exception("Idempotency key already has a different payload.");
public sealed class AssessmentNotFoundException() : Exception("Assessment was not found in this profile.");
public sealed class InvalidHistoryCursorException() : Exception("The history cursor is invalid or expired.");
