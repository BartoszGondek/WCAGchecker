using AccessAudit.ProjectManagement.Application.Repositories;
using AccessAudit.ProjectManagement.Application.Features.Projects;
using AccessAudit.ProjectManagement.Domain.Aggregates;
using AccessAudit.ProjectManagement.Domain.Entities;
using AccessAudit.ProjectManagement.Domain.Exceptions;
using Moq;

namespace AccessAudit.ProjectManagement.Application.Tests;

public class ProjectLifecycleHandlerTests
{
    private readonly Mock<IProjectRepository> _projects = new();


    [Fact]
    public async Task GetProjects_ReturnsMaterializedReadModels()
    {
        var project = new Project("https://example.com");
        _projects.Setup(r => r.GetAllReadOnlyAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { project });
        var dto = Assert.Single(await new GetAllProjectsQueryHandler(_projects.Object).HandleAsync(new GetAllProjectsQuery()));
        Assert.Equal(project.Id, dto.Id);
        Assert.Equal("Registered", dto.State);
    }

    [Fact]
    public async Task DeleteProject_WhenExists_DelegatesToRepository()
    {
        var project = ExistingProject();
        await new DeleteProjectCommandHandler(_projects.Object).HandleAsync(new DeleteProjectCommand(project.Id));
        _projects.Verify(r => r.DeleteAsync(project, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteProject_WhenMissing_DoesNotDelete()
    {
        await Assert.ThrowsAsync<ProjectNotFoundException>(() => new DeleteProjectCommandHandler(_projects.Object).HandleAsync(new DeleteProjectCommand(Guid.NewGuid())));
        _projects.Verify(r => r.DeleteAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CompleteAudit_WhenExtracted_SavesTerminalState()
    {
        var project = ExistingProject();
        project.ExtractDom();
        var dto = await new CompleteAuditCommandHandler(_projects.Object).HandleAsync(new CompleteAuditCommand(project.Id));
        Assert.Equal("AuditCompleted", dto.State);
        _projects.Verify(r => r.SaveAsync(project, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CompleteAudit_WhenRegistered_DoesNotSave()
    {
        var project = ExistingProject();
        await Assert.ThrowsAsync<InvalidProjectAuditTransitionException>(() => new CompleteAuditCommandHandler(_projects.Object).HandleAsync(new CompleteAuditCommand(project.Id)));
        _projects.Verify(r => r.SaveAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExtractDom_WhenCompleted_DoesNotSaveScope()
    {
        var project = ExistingProject();
        project.ExtractDom();
        project.CompleteAudit();

        await Assert.ThrowsAsync<InvalidProjectAuditTransitionException>(() =>
            new ExtractDomAndCaptureScreenshotsCommandHandler(_projects.Object).HandleAsync(new ExtractDomAndCaptureScreenshotsCommand(project.Id, "<html/>", [])));

        _projects.Verify(r => r.SaveAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private Project ExistingProject()
    {
        var project = new Project("https://example.com");
        _projects.Setup(r => r.GetByIdAsync(project.Id, It.IsAny<CancellationToken>())).ReturnsAsync(project);
        _projects.Setup(r => r.GetByIdReadOnlyAsync(project.Id, It.IsAny<CancellationToken>())).ReturnsAsync(project);
        return project;
    }
}