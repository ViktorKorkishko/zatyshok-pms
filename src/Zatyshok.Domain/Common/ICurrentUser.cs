namespace Zatyshok.Domain.Common;

/// <summary>
/// Who makes the current request (FR-01): the author of a booking history record (FR-17) and of an audit entry
/// (FR-04). The API reads it from the access token; outside a request (the seed, the Worker) nobody is signed in
/// and the author is the system.
/// </summary>
public interface ICurrentUser
{
    /// <summary>The signed-in user, or null for an anonymous request and for the system.</summary>
    Guid? UserId { get; }

    /// <summary>Full name of a signed-in staff member (UC-10); null for guests and anonymous requests.</summary>
    string? FullName { get; }

    /// <summary>Id of the HTTP request (X-Correlation-Id) that links the audit entries of one operation.</summary>
    string? CorrelationId { get; }

    /// <summary>
    /// The user has this role (a code of RoleCodes). The API has already checked that the role opens the endpoint;
    /// a service asks when the rule of an operation differs by role, e.g. a housekeeper sees only the own tasks (FR-28).
    /// </summary>
    bool IsInRole(string roleCode);
}

/// <summary>Nobody: the seed, background jobs and tests of services without a request.</summary>
public sealed class SystemUser : ICurrentUser
{
    public static readonly SystemUser Instance = new();

    public Guid? UserId => null;

    public string? FullName => null;

    public string? CorrelationId => null;

    public bool IsInRole(string roleCode) => false;
}
