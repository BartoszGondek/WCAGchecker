namespace AccessAudit.ProjectManagement.Application.Abstractions;

/// <summary>An intention to change state. Handled with EF Core change tracking enabled.</summary>
public interface ICommand<TResponse>;

public interface ICommandHandler<in TCommand, TResponse> where TCommand : ICommand<TResponse>
{
    Task<TResponse> HandleAsync(TCommand command, CancellationToken cancellationToken = default);
}

/// <summary>A side-effect-free read. Handled without change tracking.</summary>
public interface IQuery<TResponse>;

public interface IQueryHandler<in TQuery, TResponse> where TQuery : IQuery<TResponse>
{
    Task<TResponse> HandleAsync(TQuery query, CancellationToken cancellationToken = default);
}
