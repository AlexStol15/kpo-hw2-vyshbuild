namespace Analysis;

public sealed record Submission(
    Guid SubmissionId,
    string Student,
    string AssignmentId,
    Guid ArtifactId,
    string OriginalFileName,
    DateTimeOffset SubmittedAt);

public sealed record BuildReport(
    Guid SubmissionId,
    string Student,
    string AssignmentId,
    Guid ArtifactId,
    string OriginalFileName,
    DateTimeOffset SubmittedAt,
    DateTimeOffset AnalyzedAt,
    string Status,
    bool Success,
    string[] Details);

public sealed record CheckResult(bool Success, string[] Details);

