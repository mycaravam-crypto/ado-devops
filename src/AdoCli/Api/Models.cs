namespace AdoCli.Api;

using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record ConnectionData(Identity AuthenticatedUser);

public sealed record Identity(Guid Id, string ProviderDisplayName);

public sealed record ListResponse<T>(List<T> Value);

public sealed record ProjectRef(string Name);

public sealed record Repository(Guid Id, string Name, string? DefaultBranch, string? RemoteUrl, string? WebUrl, ProjectRef Project);

public sealed record IdentityRef(string DisplayName)
{
    /// <summary>Opaque identity id; kept as text so an unexpected id format never breaks deserializing other commands.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UniqueName { get; init; }
}

public sealed record PrComment(int Id, IdentityRef? Author, DateTimeOffset? PublishedDate,
    string? CommentType, bool IsDeleted = false);
public sealed record PrThread(int Id, List<PrComment>? Comments, bool IsDeleted = false);

/// <summary>Vote: 10 approved, 5 approved with suggestions, 0 none, -5 waiting for author, -10 rejected.</summary>
public sealed record Reviewer(string DisplayName, int Vote);

public sealed record CommitRef(string CommitId);

public sealed record GitUser(string Name, DateTime Date, string? Email = null);

public sealed record Commit(string CommitId, string? Comment, GitUser? Author);

public sealed record GitItem(string Path, bool IsFolder);

public sealed record GitChange(GitItem Item, string ChangeType, string? OriginalPath);

public sealed record CommitDiffs(List<GitChange> Changes);

/// <summary>A commit with the details of GET commits/{id}; <see cref="WorkItems"/> is null when the server did not report links.</summary>
public sealed record GitCommit(string CommitId, List<string>? Parents, GitUser? Author, GitUser? Committer, string? Comment, List<ResourceRef>? WorkItems);

/// <summary>A changed file; <see cref="OriginalPath"/> is set for renames.</summary>
public sealed record Change(string Path, string ChangeType, string? OriginalPath);

public sealed record ResourceRef(string Id, string? Url = null);

public sealed record PullRequest(
    int PullRequestId,
    string Title,
    string? Description,
    string Status,
    IdentityRef CreatedBy,
    Repository Repository,
    string SourceRefName,
    string TargetRefName,
    CommitRef? LastMergeSourceCommit,
    CommitRef? LastMergeTargetCommit,
    List<Reviewer>? Reviewers,
    DateTimeOffset? CreationDate = null,
    DateTimeOffset? ClosedDate = null,
    IdentityRef? ClosedBy = null);

/// <summary>Work item fields are kept raw: their set and shape depend on the process template.</summary>
public sealed record WorkItem(int Id, Dictionary<string, JsonElement> Fields)
{
    /// <summary>The revision these fields belong to.</summary>
    public int? Rev { get; init; }

    /// <summary>The REST URL of the work item (or of the revision read).</summary>
    public string? Url { get; init; }

    /// <summary>Links to other work items and artifacts; only sent with $expand=relations.</summary>
    public List<WorkItemRelation>? Relations { get; init; }

    /// <summary>A field as text; identity fields (objects since Server 2019) yield their display name.</summary>
    public string Field(string name) => Fields.GetValueOrDefault(name) switch
    {
        { ValueKind: JsonValueKind.Object } o when o.TryGetProperty("displayName", out var n) => n.GetString() ?? "",
        { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null } => "",
        var v => v.ToString(),
    };

    /// <summary>
    /// A field as text that can be written back: like <see cref="Field"/>, but identities as "Display Name &lt;unique name&gt;",
    /// which the server resolves unambiguously.
    /// </summary>
    public string Value(string name) => Fields.GetValueOrDefault(name) is { ValueKind: JsonValueKind.Object } o
        && o.TryGetProperty("displayName", out var n) && o.TryGetProperty("uniqueName", out var u) && u.GetString() is { Length: > 0 } unique
        ? $"{n.GetString()} <{unique}>"
        : Field(name);
}

/// <summary>A link of a work item: <see cref="Rel"/> is the link type, e.g. System.LinkTypes.Hierarchy-Reverse for its parent.</summary>
public sealed record WorkItemRelation(string Rel, string Url);

public sealed record WorkItemRef(int Id);

public sealed record WorkItemTypeInfo(string Name, string? ReferenceName);

public sealed record WiqlResult(List<WorkItemRef> WorkItems);

/// <summary>
/// Which work items a query returns. By default open ones assigned to the current user; <see cref="Everyone"/> drops the
/// assignee condition, a state of "any" the state condition. Text matches (CONTAINS) ignore case.
/// </summary>
public sealed record WorkItemFilter
{
    public bool Everyone { get; init; }
    public string? AssignedTo { get; init; }
    public IReadOnlyCollection<string> Types { get; init; } = [];
    public IReadOnlyCollection<string> States { get; init; } = [];
    public string? Area { get; init; }
    public string? Iteration { get; init; }
    public IReadOnlyCollection<string> Tags { get; init; } = [];
    public string? TitleContains { get; init; }
    /// <summary>Text in the title or the description.</summary>
    public string? Contains { get; init; }
    /// <summary>A WIQL condition of its own, ANDed with the rest.</summary>
    public string? Wiql { get; init; }
    /// <summary>Stable ascending ID order for keyset pagination.</summary>
    public bool OrderById { get; init; }
}

public sealed record DefinitionRef(int Id, string Name);

public sealed record Link(string Href);

public sealed record BuildLinks(Link? Web);

public sealed record Build(
    int Id,
    string BuildNumber,
    string Status,
    string? Result,
    DefinitionRef Definition,
    string? SourceBranch,
    IdentityRef? RequestedFor,
    [property: JsonPropertyName("_links")] BuildLinks? Links);

/// <summary>A reference by id; the test API sends these ids as strings.</summary>
public sealed record IdRef(int Id);

public sealed record TestPlan(int Id, string Name, string? State, string? Iteration, IdRef? RootSuite);

/// <summary>SuiteType: StaticTestSuite, DynamicTestSuite (query-based) or RequirementTestSuite; the root suite has no parent.</summary>
public sealed record TestSuite(int Id, string Name, string? SuiteType, IdRef? Parent);

public sealed record SuiteTestCase(IdRef TestCase);

/// <summary>A test point is one test case in a suite and configuration, with its latest outcome.</summary>
public sealed record TestPointInfo(int Id, TestPointCaseRef? TestCase, System.Text.Json.JsonElement? Configuration, string? Outcome, string? State);
/// <summary>Legacy test points encode test-case IDs as JSON strings, unlike suite case references.</summary>
public sealed record TestPointCaseRef(string Id);

public sealed record TestRunInfo(int Id, DateTimeOffset? StartedDate, DateTimeOffset? CompletedDate);
public sealed record TestResultInfo(int Id, IdRef? TestCase, string? Outcome, string? State, string? ErrorMessage);

/// <summary>
/// A work item template of a team: a name, the work item type it is for and preset field values, keyed by reference name.
/// Lists return templates without <see cref="Fields"/>; the server stores every value as a string.
/// </summary>
public sealed record WorkItemTemplate(Guid Id, string Name, string? Description, string WorkItemTypeName, Dictionary<string, string>? Fields = null);

/// <summary>A team, e.g. the default team of a project.</summary>
public sealed record TeamRef(Guid Id, string Name);

public sealed record Project(Guid Id, string Name, TeamRef? DefaultTeam);

/// <summary>A wiki of a project: Type is "projectWiki" (the default wiki) or "codeWiki" (published from a folder of a Git repository).</summary>
public sealed record Wiki(Guid Id, string Name, string Type, Guid? RepositoryId = null, string? MappedPath = null, string? RemoteUrl = null, List<WikiVersion>? Versions = null)
{
    /// <summary>True for a wiki published from a repository folder; its pages are read and written on a branch.</summary>
    public bool IsCodeWiki => Type.Equals("codeWiki", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A published branch of a code wiki, e.g. "main".</summary>
public sealed record WikiVersion(string Version);

/// <summary>A wiki page; <see cref="Content"/> is only set when it was asked for, <see cref="SubPages"/> only with a recursion level.</summary>
public sealed record WikiPage(string Path, int? Id = null, string? Content = null, string? GitItemPath = null, bool IsParentPage = false, int? Order = null, string? RemoteUrl = null, List<WikiPage>? SubPages = null);
