namespace Storage;

public sealed record Submission(
    Guid SubmissionId,
    string Student,
    string AssignmentId,
    Guid ArtifactId,
    string OriginalFileName,
    DateTimeOffset SubmittedAt);

