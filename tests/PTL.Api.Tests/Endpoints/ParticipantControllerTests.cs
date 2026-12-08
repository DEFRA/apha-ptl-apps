using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PTL.Api.Controllers;
using PTL.Api.Tests.Participant;
using PTL.Contracts.Participant;
using PTL.Core.Participant;

namespace PTL.Api.Tests.Endpoints;

public class ParticipantControllerTests
{
    private static ParticipantController CreateController(
        FakeParticipantRepository repository,
        FakePendingParticipantUpdateRepository? pendingRepository = null,
        FakeParticipantViewerRepository? participantViewerRepository = null,
        FakeViewerRepository? viewerRepository = null)
    {
        var controller = new ParticipantController(
            new ParticipantService(
                repository,
                pendingRepository ?? new FakePendingParticipantUpdateRepository(),
                new PTL.Api.Tests.Notifications.FakeParticipantUpdateNotifier(),
                participantViewerRepository ?? new FakeParticipantViewerRepository(),
                viewerRepository ?? new FakeViewerRepository(),
                new PTL.Api.Tests.Customer.FakeCustomerRepository(),
                NullLogger<ParticipantService>.Instance),
            NullLogger<ParticipantController>.Instance);

        var services = new ServiceCollection().AddMvc().Services.BuildServiceProvider();
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { RequestServices = services }
        };

        return controller;
    }

    private static int _labCodeSequence = 2000;

    private static ParticipantRequest ValidCreateRequest(Guid customerId, string labName = "Sample Lab") => new(
        CustomerId: customerId,
        SsoId: Guid.NewGuid(),
        LabCode: Interlocked.Increment(ref _labCodeSequence).ToString(System.Globalization.CultureInfo.InvariantCulture),
        LabName: labName,
        LabTypeId: Guid.NewGuid(),
        ContactName: "Alice Example",
        Organisation: labName,
        Address1: "1 Sample Street",
        Address2: "Sample District",
        Address3: string.Empty,
        Address4: string.Empty,
        Address5: string.Empty,
        CountryId: Guid.NewGuid(),
        Telephone: "01234 567890",
        Fax: string.Empty,
        Email: "alice@example.com",
        Email2: string.Empty,
        Comments: string.Empty,
        IsActive: true);

    private static ParticipantRequest ToUpdateRequest(ParticipantRequest request) => request;

    [Fact]
    public async Task CreateParticipant_ValidRequest_ReturnsCreatedAtAction()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.CreateParticipant(ValidCreateRequest(Guid.NewGuid()), CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Equal(nameof(ParticipantController.GetParticipant), created.ActionName);
        Assert.IsType<ParticipantResponse>(created.Value);
    }

    [Fact]
    public async Task CreateParticipant_InvalidRequest_ReturnsValidationProblem()
    {
        var controller = CreateController(new FakeParticipantRepository());
        var invalidRequest = ValidCreateRequest(Guid.NewGuid()) with { LabName = string.Empty, Email = "not-an-email" };

        var result = await controller.CreateParticipant(invalidRequest, CancellationToken.None);

        var objectResult = Assert.IsType<BadRequestObjectResult>(result.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(objectResult.Value);
        Assert.True(problem.Errors.ContainsKey(nameof(PTL.Core.Participant.Participant.LabName)));
    }

    [Fact]
    public async Task SearchParticipants_ReturnsPagedSummariesForTheCustomer()
    {
        var customerId = Guid.NewGuid();
        var controller = CreateController(new FakeParticipantRepository());
        await controller.CreateParticipant(ValidCreateRequest(customerId, "Alpha Lab"), CancellationToken.None);
        await controller.CreateParticipant(ValidCreateRequest(customerId, "Beta Lab"), CancellationToken.None);
        await controller.CreateParticipant(ValidCreateRequest(Guid.NewGuid(), "Other Lab"), CancellationToken.None);

        var result = await controller.SearchParticipants(customerId, includeInactive: false, page: 2, pageSize: 1, cancellationToken: CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<ParticipantSearchResponse>(ok.Value);
        Assert.Equal(2, response.TotalCount);
        Assert.Equal(2, response.Page);
        Assert.Equal(1, response.PageSize);
        Assert.Single(response.Items);
    }

    [Fact]
    public async Task SearchParticipants_NoParticipants_ReturnsEmptyResponse()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.SearchParticipants(Guid.NewGuid(), cancellationToken: CancellationToken.None);

        var response = Assert.IsType<ParticipantSearchResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Empty(response.Items);
        Assert.Equal(0, response.TotalCount);
    }

    [Fact]
    public async Task UpdateParticipant_InvalidRequest_ReturnsValidationProblem()
    {
        var repository = new FakeParticipantRepository();
        var controller = CreateController(repository);
        var created = await controller.CreateParticipant(ValidCreateRequest(Guid.NewGuid()), CancellationToken.None);
        var participantId = ((ParticipantResponse)((CreatedAtActionResult)created.Result!).Value!).ParticipantId;
        var invalidRequest = ValidCreateRequest(Guid.NewGuid()) with { LabName = string.Empty };

        var result = await controller.UpdateParticipant(participantId, invalidRequest, CancellationToken.None);

        var objectResult = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.IsType<ValidationProblemDetails>(objectResult.Value);
    }

    [Fact]
    public async Task GetParticipant_UnknownParticipant_ReturnsNotFound()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.GetParticipant(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task GetParticipant_ExistingParticipant_ReturnsOk()
    {
        var repository = new FakeParticipantRepository();
        var controller = CreateController(repository);
        var customerId = Guid.NewGuid();
        var created = await controller.CreateParticipant(ValidCreateRequest(customerId), CancellationToken.None);
        var participantId = ((ParticipantResponse)((CreatedAtActionResult)created.Result!).Value!).ParticipantId;

        var result = await controller.GetParticipant(participantId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(participantId, ((ParticipantResponse)ok.Value!).ParticipantId);
    }

    [Fact]
    public async Task GetParticipants_ReturnsSummaryList()
    {
        var controller = CreateController(new FakeParticipantRepository());
        var customerId = Guid.NewGuid();
        await controller.CreateParticipant(ValidCreateRequest(customerId, "Alpha Lab"), CancellationToken.None);
        await controller.CreateParticipant(ValidCreateRequest(customerId, "Beta Lab"), CancellationToken.None);

        var result = await controller.GetParticipants(customerId, includeInactive: false, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var summaries = Assert.IsType<IReadOnlyList<ParticipantSummaryResponse>>(ok.Value, exactMatch: false);
        Assert.Equal(2, summaries.Count);
    }

    [Fact]
    public async Task SearchParticipants_FiltersByStatusAndPagesResults()
    {
        var controller = CreateController(new FakeParticipantRepository());
        var customerId = Guid.NewGuid();
        await controller.CreateParticipant(ValidCreateRequest(customerId, "Alpha Lab"), CancellationToken.None);
        await controller.CreateParticipant(ValidCreateRequest(customerId, "Beta Lab") with { IsActive = false }, CancellationToken.None);

        var activeOnly = await controller.SearchParticipants(customerId, includeInactive: false, page: 1, pageSize: 20, cancellationToken: CancellationToken.None);
        var everyone = await controller.SearchParticipants(customerId, includeInactive: true, page: 1, pageSize: 20, cancellationToken: CancellationToken.None);

        var activeResponse = Assert.IsType<ParticipantSearchResponse>(Assert.IsType<OkObjectResult>(activeOnly.Result).Value);
        Assert.Equal("Alpha Lab", Assert.Single(activeResponse.Items).LabName);
        var allResponse = Assert.IsType<ParticipantSearchResponse>(Assert.IsType<OkObjectResult>(everyone.Result).Value);
        Assert.Equal(2, allResponse.TotalCount);
    }

    [Fact]
    public async Task UpdateParticipant_UnknownParticipant_ReturnsNotFound()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.UpdateParticipant(Guid.NewGuid(), ToUpdateRequest(ValidCreateRequest(Guid.NewGuid())), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task UpdateParticipant_ExistingParticipant_ReturnsOkWithUpdatedFields()
    {
        var repository = new FakeParticipantRepository();
        var controller = CreateController(repository);
        var customerId = Guid.NewGuid();
        var created = await controller.CreateParticipant(ValidCreateRequest(customerId), CancellationToken.None);
        var participantId = ((ParticipantResponse)((CreatedAtActionResult)created.Result!).Value!).ParticipantId;
        var update = ToUpdateRequest(ValidCreateRequest(customerId, "Updated Lab"));

        var result = await controller.UpdateParticipant(participantId, update, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal("Updated Lab", ((ParticipantResponse)ok.Value!).LabName);
    }

    [Fact]
    public async Task DeactivateParticipant_UnknownParticipant_ReturnsNotFound()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.DeactivateParticipant(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task DeactivateParticipant_ExistingParticipant_ReturnsOkWithInactiveParticipant()
    {
        var repository = new FakeParticipantRepository();
        var controller = CreateController(repository);
        var created = await controller.CreateParticipant(ValidCreateRequest(Guid.NewGuid()), CancellationToken.None);
        var participantId = ((ParticipantResponse)((CreatedAtActionResult)created.Result!).Value!).ParticipantId;

        var result = await controller.DeactivateParticipant(participantId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.False(((ParticipantResponse)ok.Value!).IsActive);
    }

    [Fact]
    public async Task ReactivateParticipant_UnknownParticipant_ReturnsNotFound()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.ReactivateParticipant(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task ReactivateParticipant_ExistingParticipant_ReturnsOkWithActiveParticipant()
    {
        var repository = new FakeParticipantRepository();
        var controller = CreateController(repository);
        var created = await controller.CreateParticipant(ValidCreateRequest(Guid.NewGuid()), CancellationToken.None);
        var participantId = ((ParticipantResponse)((CreatedAtActionResult)created.Result!).Value!).ParticipantId;
        await controller.DeactivateParticipant(participantId, CancellationToken.None);

        var result = await controller.ReactivateParticipant(participantId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        Assert.True(((ParticipantResponse)ok.Value!).IsActive);
    }

    [Fact]
    public async Task DeactivateParticipant_StoredParticipantFailsValidation_ReturnsValidationProblem()
    {
        var repository = new FakeParticipantRepository();
        var controller = CreateController(repository);
        var participantId = await SeedInvalidParticipantAsync(repository);

        var result = await controller.DeactivateParticipant(participantId, CancellationToken.None);

        var objectResult = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.IsType<ValidationProblemDetails>(objectResult.Value);
    }

    [Fact]
    public async Task ReactivateParticipant_StoredParticipantFailsValidation_ReturnsValidationProblem()
    {
        var repository = new FakeParticipantRepository();
        var controller = CreateController(repository);
        var participantId = await SeedInvalidParticipantAsync(repository);

        var result = await controller.ReactivateParticipant(participantId, CancellationToken.None);

        var objectResult = Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.IsType<ValidationProblemDetails>(objectResult.Value);
    }

    // Writes straight to the repository so the row bypasses ParticipantService's validation and the
    // later Deactivate/Reactivate re-validation fails, as it would for legacy data missing a lab name.
    private static async Task<Guid> SeedInvalidParticipantAsync(FakeParticipantRepository repository)
    {
        var participant = new PTL.Core.Participant.Participant
        {
            ParticipantId = Guid.NewGuid(),
            SsoId = Guid.NewGuid(),
            CustomerId = Guid.NewGuid(),
            LabCode = "LAB-001",
            LabName = string.Empty,
            IsActive = true
        };

        var created = await repository.CreateAsync(participant, CancellationToken.None);
        return created.ParticipantId;
    }

    [Fact]
    public async Task GetParticipantViewers_UnknownParticipant_ReturnsNotFound()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.GetParticipantViewers(Guid.NewGuid(), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task GetParticipantViewers_ExistingParticipant_ReturnsOkWithViewers()
    {
        var repository = new FakeParticipantRepository();
        var participant = await repository.CreateAsync(new PTL.Core.Participant.Participant
        {
            ParticipantId = Guid.NewGuid(),
            SsoId = Guid.NewGuid(),
            CustomerId = Guid.NewGuid(),
            LabCode = "LAB-001",
            LabName = "Sample Lab",
            LabTypeId = Guid.NewGuid(),
            ContactName = "Alice Example",
            Organisation = "Sample Lab",
            Address1 = "1 Sample Street",
            Address2 = "Sample District",
            CountryId = Guid.NewGuid(),
            Telephone = "01234 567890",
            Email = "alice@example.com",
            IsActive = true
        }, CancellationToken.None);
        var viewerRepository = new FakeViewerRepository();
        viewerRepository.Viewers.Add(new PTL.Core.Viewer.ViewerEntity { ViewerId = Guid.NewGuid(), Name = "Viewer One", Email = "one@example.com" });
        var controller = CreateController(repository, viewerRepository: viewerRepository);

        var result = await controller.GetParticipantViewers(participant.ParticipantId, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<ParticipantViewerAssignmentResponse>(ok.Value);
        Assert.Equal(participant.CustomerId, response.CustomerId);
        Assert.Equal("LAB-001", response.LabCode);
        Assert.Equal("Sample Lab", response.LabName);
        Assert.True(response.IsActive);
        Assert.Single(response.AvailableViewers);
        Assert.Empty(response.AssignedViewers);
    }

    [Fact]
    public async Task UpdateParticipantViewers_UnknownParticipant_ReturnsNotFound()
    {
        var controller = CreateController(new FakeParticipantRepository());

        var result = await controller.UpdateParticipantViewers(Guid.NewGuid(), new UpdateParticipantViewersRequest([]), CancellationToken.None);

        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task UpdateParticipantViewers_ExistingParticipant_ReturnsNoContent()
    {
        var repository = new FakeParticipantRepository();
        var participant = await repository.CreateAsync(new PTL.Core.Participant.Participant
        {
            ParticipantId = Guid.NewGuid(),
            SsoId = Guid.NewGuid(),
            CustomerId = Guid.NewGuid(),
            LabCode = "LAB-001",
            LabName = "Sample Lab",
            LabTypeId = Guid.NewGuid(),
            ContactName = "Alice Example",
            Organisation = "Sample Lab",
            Address1 = "1 Sample Street",
            Address2 = "Sample District",
            CountryId = Guid.NewGuid(),
            Telephone = "01234 567890",
            Email = "alice@example.com",
            IsActive = true
        }, CancellationToken.None);
        var controller = CreateController(repository);

        var result = await controller.UpdateParticipantViewers(participant.ParticipantId, new UpdateParticipantViewersRequest([Guid.NewGuid()]), CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
    }
}
