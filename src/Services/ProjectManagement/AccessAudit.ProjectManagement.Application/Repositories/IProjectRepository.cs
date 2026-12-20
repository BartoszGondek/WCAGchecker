using AccessAudit.ProjectManagement.Domain.Aggregates;

namespace AccessAudit.ProjectManagement.Application.Repositories;

public interface IProjectRepository
{
    /// <summary>Loads the whole aggregate (with scopes) for modification; changes are tracked.</summary>
    Task<Project?> GetByIdAsync(Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>Loads the whole aggregate (with scopes) for queries; changes are not tracked.</summary>
    Task<Project?> GetByIdReadOnlyAsync(Guid projectId, CancellationToken cancellationToken = default);

    /// <summary>Lists projects without their scopes; changes are not tracked.</summary>
    Task<IReadOnlyCollection<Project>> GetAllReadOnlyAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(Project project, CancellationToken cancellationToken = default);
    Task DeleteAsync(Project project, CancellationToken cancellationToken = default);
}
