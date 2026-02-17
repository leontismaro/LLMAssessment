namespace LLMAssessment.App.ServiceContracts;

/// <summary>
///     应用介绍信息。
/// </summary>
public sealed record AppAboutInfo(
    string Name,
    string Version,
    string Author,
    string License,
    string RepositoryUrl
);
