using AccessAudit.ProjectManagement.Application.Repositories;
using AccessAudit.ProjectManagement.Application.Features.Projects;
using AccessAudit.ProjectManagement.Domain.Aggregates;
using AccessAudit.ProjectManagement.Domain.Entities;
using AccessAudit.ProjectManagement.Domain.Exceptions;
using Moq;
using Xunit;

namespace AccessAudit.ProjectManagement.Application.Tests;

public class ProjectCommandAndQueryHandlerTests
{
    private readonly Mock<IProjectRepository> _projects = new();


    [Fact]
    public async Task RegisterWebsite_WhenValid_SavesProject()
    {
        var dto = await new RegisterWebsiteCommandHandler(_projects.Object).HandleAsync(new RegisterWebsiteCommand("https://example.com"));
        Assert.Equal("https://example.com", dto.WebsiteUrl);
        _projects.Verify(r => r.SaveAsync(It.Is<Project>(p => p.Id == dto.Id), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterWebsite_WhenInvalid_NeverSaves()
    {
        await Assert.ThrowsAsync<InvalidWebsiteUrlException>(() => new RegisterWebsiteCommandHandler(_projects.Object).HandleAsync(new RegisterWebsiteCommand("bad")));
        _projects.Verify(r => r.SaveAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SelectAuditParameters_WhenProjectExists_UpdatesAndSaves()
    {
        var project = ExistingProject();
        var dto = await new SelectAuditParametersCommandHandler(_projects.Object).HandleAsync(new SelectAuditParametersCommand(project.Id, "2.2"));
        Assert.Equal("2.2", dto.WcagVersion);
        _projects.Verify(r => r.SaveAsync(project, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SelectAuditParameters_WhenUnsupported_NeverSaves()
    {
        var project = ExistingProject();
        await Assert.ThrowsAsync<UnsupportedWcagVersionException>(() => new SelectAuditParametersCommandHandler(_projects.Object).HandleAsync(new SelectAuditParametersCommand(project.Id, "3.0")));
        _projects.Verify(r => r.SaveAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SelectAuditParameters_WhenMissing_ThrowsWithIdAndNeverSaves()
    {
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<ProjectNotFoundException>(() => new SelectAuditParametersCommandHandler(_projects.Object).HandleAsync(new SelectAuditParametersCommand(id, "2.2")));
        _projects.Verify(r => r.SaveAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetProject_WhenExists_ReturnsReadModel()
    {
        var project = ExistingProject();
        var dto = await new GetProjectByIdQueryHandler(_projects.Object).HandleAsync(new GetProjectByIdQuery(project.Id));
        Assert.NotNull(dto);
        Assert.Equal(project.Id, dto.Id);
    }

    [Fact]
    public async Task GetProject_WhenMissing_ReturnsNull()
    {
        Assert.Null(await new GetProjectByIdQueryHandler(_projects.Object).HandleAsync(new GetProjectByIdQuery(Guid.NewGuid())));
    }

    [Fact]
    public async Task ExtractDomAndCaptureScreenshots_WhenValid_SavesScope()
    {
        var project = ExistingProject();
        var dto = await new ExtractDomAndCaptureScreenshotsCommandHandler(_projects.Object).HandleAsync(new ExtractDomAndCaptureScreenshotsCommand(project.Id, "<html></html>", ["home.png"]));
        Assert.Equal(project.Id, dto.ProjectId);
        _projects.Verify(r => r.SaveAsync(It.Is<Project>(p => p.Id == project.Id), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ExtractDomAndCaptureScreenshots_WhenDomEmpty_NeverSaves()
    {
        var project = ExistingProject();
        await Assert.ThrowsAsync<EmptyDomException>(() => new ExtractDomAndCaptureScreenshotsCommandHandler(_projects.Object).HandleAsync(new ExtractDomAndCaptureScreenshotsCommand(project.Id, "", [])));
        _projects.Verify(r => r.SaveAsync(It.IsAny<Project>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExtractDomAndCaptureScreenshots_WhenProjectMissing_NeverSaves()
    {
        await Assert.ThrowsAsync<ProjectNotFoundException>(() => new ExtractDomAndCaptureScreenshotsCommandHandler(_projects.Object).HandleAsync(new ExtractDomAndCaptureScreenshotsCommand(Guid.NewGuid(), "<html></html>", [])));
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