using Microsoft.Extensions.Logging.Abstractions;
using PTL.Core.Participant;
using PTL.Core.Viewer;
using ParticipantEntity = PTL.Core.Participant.Participant;

namespace PTL.Api.Tests.Participant;

public class ParticipantServiceTests
{
    private static ParticipantService CreateService(
        FakeParticipantRepository repository,
        FakePendingParticipantUpdateRepository? pendingRepository = null,
        FakeParticipantViewerRepository? participantViewerRepository = null,
        FakeViewerRepository? viewerRepository = null,
        PTL.Api.Tests.Customer.FakeCustomerRepository? customerRepository = null) =>
        new(
            repository,
            pendingRepository ?? new FakePendingParticipantUpdateRepository(),
            new PTL.Api.Tests.Notifications.FakeParticipantUpdateNotifier(),
            participantViewerRepository ?? new FakeParticipantViewerRepository(),
            viewerRepository ?? new FakeViewerRepository(),
            customerRepository ?? new PTL.Api.Tests.Customer.FakeCustomerRepository(),
            NullLogger<ParticipantService>.Instance);

    private static int _labCodeSequence = 1000;

    private static string NextLabCode() => Interlocked.Increment(ref _labCodeSequence).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static ParticipantEntity ValidActiveParticipant(string labName = "Alpha Lab") => new()
    {
        CustomerId = Guid.NewGuid(),
        SsoId = Guid.NewGuid(),
        LabCode = NextLabCode(),
        LabName = labName,
        LabTypeId = Guid.NewGuid(),
        ContactName = "Alice Example",
        Organisation = "Alpha Organisation",
        Address1 = "1 Sample Street",
        Address2 = "Sample District",
        CountryId = Guid.NewGuid(),
        Telephone = "01234 567890",
        Email = "alice@example.com",
        IsActive = true
    };

    [Fact]
    public async Task CreateParticipantAsync_ValidParticipant_PersistsAndAssignsId()
    {
        var service = CreateService(new FakeParticipantRepository());

        var created = await service.CreateParticipantAsync(ValidActiveParticipant());

        Assert.NotEqual(Guid.Empty, created.ParticipantId);
        Assert.True(created.IsActive);
        Assert.Matches("^[0-9]{4}$", created.LabCode);
    }

    [Fact]
    public async Task CreateParticipantAsync_WithoutSsoId_GeneratesOne()
    {
        var service = CreateService(new FakeParticipantRepository());
        var participant = ValidActiveParticipant();
        participant.SsoId = Guid.Empty;

        var created = await service.CreateParticipantAsync(participant);

        Assert.NotEqual(Guid.Empty, created.SsoId);
    }

    [Fact]
    public async Task SearchParticipantsAsync_ExcludesInactiveUnlessRequestedAndOnlyReturnsTheCustomersParticipants()
    {
        var service = CreateService(new FakeParticipantRepository());
        var customerId = Guid.NewGuid();
        var active = ValidActiveParticipant("Alpha Lab");
        active.CustomerId = customerId;
        var inactive = ValidActiveParticipant("Beta Lab");
        inactive.CustomerId = customerId;
        inactive.IsActive = false;
        await service.CreateParticipantAsync(active);
        await service.CreateParticipantAsync(inactive);
        await service.CreateParticipantAsync(ValidActiveParticipant("Other Customer Lab"));

        var activeOnly = await service.SearchParticipantsAsync(customerId, includeInactive: false, page: 1, pageSize: 20);
        var everyone = await service.SearchParticipantsAsync(customerId, includeInactive: true, page: 1, pageSize: 20);

        Assert.Equal(1, activeOnly.TotalCount);
        Assert.Equal("Alpha Lab", Assert.Single(activeOnly.Items).LabName);
        Assert.Equal(2, everyone.TotalCount);
    }

    [Fact]
    public async Task SearchParticipantsAsync_PagesResults()
    {
        var service = CreateService(new FakeParticipantRepository());
        var customerId = Guid.NewGuid();
        foreach (var name in new[] { "Alpha Lab", "Beta Lab", "Gamma Lab" })
        {
            var participant = ValidActiveParticipant(name);
            participant.CustomerId = customerId;
            await service.CreateParticipantAsync(participant);
        }

        var secondPage = await service.SearchParticipantsAsync(customerId, false, page: 2, pageSize: 2);
        var beyondLastPage = await service.SearchParticipantsAsync(customerId, false, page: 3, pageSize: 2);

        Assert.Equal(3, secondPage.TotalCount);
        Assert.Single(secondPage.Items);
        Assert.Empty(beyondLastPage.Items);
        Assert.Equal(3, beyondLastPage.TotalCount);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-3, 500)]
    [InlineData(1, 0)]
    public async Task SearchParticipantsAsync_InvalidPageOrPageSize_NormalisesToDefaults(int page, int pageSize)
    {
        var service = CreateService(new FakeParticipantRepository());
        var participant = ValidActiveParticipant();
        await service.CreateParticipantAsync(participant);

        var result = await service.SearchParticipantsAsync(participant.CustomerId, false, page, pageSize);

        Assert.Single(result.Items);
    }

    [Fact]
    public async Task SearchParticipantsAsync_UnknownCustomer_ReturnsEmptyResult()
    {
        var service = CreateService(new FakeParticipantRepository());

        var result = await service.SearchParticipantsAsync(Guid.NewGuid(), false, 1, 20);

        Assert.Empty(result.Items);
        Assert.Equal(0, result.TotalCount);
    }

    [Fact]
    public async Task UpdateParticipantAsync_SetIsActiveFalse_StampsInactiveDate()
    {
        var repository = new FakeParticipantRepository();
        var service = CreateService(repository);
        var created = await service.CreateParticipantAsync(ValidActiveParticipant());
        var updatedFields = ValidActiveParticipant();
        updatedFields.IsActive = false;

        var deactivated = await service.UpdateParticipantAsync(created.ParticipantId, updatedFields);

        Assert.NotNull(deactivated);
        Assert.False(deactivated!.IsActive);
        Assert.NotNull(deactivated.InactiveDate);
    }

    [Fact]
    public async Task GetParticipantViewersAsync_UnknownParticipant_ReturnsNull()
    {
        var service = CreateService(new FakeParticipantRepository());

        var result = await service.GetParticipantViewersAsync(Guid.NewGuid());

        Assert.Null(result);
    }

    [Fact]
    public async Task GetParticipantViewersAsync_NoAssignedViewers_AllViewersAvailable()
    {
        var repository = new FakeParticipantRepository();
        var service = CreateService(repository, viewerRepository: new FakeViewerRepository());
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var viewerRepository = new FakeViewerRepository();
        viewerRepository.Viewers.Add(new ViewerEntity { ViewerId = Guid.NewGuid(), Name = "Viewer One", Email = "one@example.com" });
        var serviceWithViewer = CreateService(repository, viewerRepository: viewerRepository);

        var result = await serviceWithViewer.GetParticipantViewersAsync(created.ParticipantId);

        Assert.NotNull(result);
        Assert.Single(result!.AvailableViewers);
        Assert.Empty(result.AssignedViewers);
    }

    [Fact]
    public async Task GetParticipantViewersAsync_AssignedViewer_ExcludedFromAvailable()
    {
        var repository = new FakeParticipantRepository();
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var viewerId = Guid.NewGuid();
        var viewerRepository = new FakeViewerRepository();
        viewerRepository.Viewers.Add(new ViewerEntity { ViewerId = viewerId, Name = "Viewer One", Email = "one@example.com" });
        var participantViewerRepository = new FakeParticipantViewerRepository();
        await participantViewerRepository.AddAsync(Guid.NewGuid(), viewerId, created.ParticipantId);
        var service = CreateService(repository, participantViewerRepository: participantViewerRepository, viewerRepository: viewerRepository);

        var result = await service.GetParticipantViewersAsync(created.ParticipantId);

        Assert.NotNull(result);
        Assert.Empty(result!.AvailableViewers);
        Assert.Single(result.AssignedViewers);
        Assert.Equal(viewerId, result.AssignedViewers[0].ViewerId);
    }

    [Fact]
    public async Task UpdateParticipantViewersAsync_UnknownParticipant_ReturnsFalse()
    {
        var service = CreateService(new FakeParticipantRepository());

        var result = await service.UpdateParticipantViewersAsync(Guid.NewGuid(), []);

        Assert.False(result);
    }

    [Fact]
    public async Task UpdateParticipantViewersAsync_AddsNewViewer()
    {
        var repository = new FakeParticipantRepository();
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var participantViewerRepository = new FakeParticipantViewerRepository();
        var service = CreateService(repository, participantViewerRepository: participantViewerRepository);
        var viewerId = Guid.NewGuid();

        var result = await service.UpdateParticipantViewersAsync(created.ParticipantId, [viewerId]);

        Assert.True(result);
        Assert.Single(participantViewerRepository.Assignments);
        Assert.Equal(viewerId, participantViewerRepository.Assignments[0].ViewerId);
    }

    [Fact]
    public async Task UpdateParticipantViewersAsync_RemovesViewerNotInTargetList()
    {
        var repository = new FakeParticipantRepository();
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var participantViewerRepository = new FakeParticipantViewerRepository();
        var viewerId = Guid.NewGuid();
        await participantViewerRepository.AddAsync(Guid.NewGuid(), viewerId, created.ParticipantId);
        var service = CreateService(repository, participantViewerRepository: participantViewerRepository);

        var result = await service.UpdateParticipantViewersAsync(created.ParticipantId, []);

        Assert.True(result);
        Assert.Empty(participantViewerRepository.Assignments);
    }

    [Fact]
    public async Task UpdateParticipantViewersAsync_SameTargetList_NoChanges()
    {
        var repository = new FakeParticipantRepository();
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var participantViewerRepository = new FakeParticipantViewerRepository();
        var viewerId = Guid.NewGuid();
        await participantViewerRepository.AddAsync(Guid.NewGuid(), viewerId, created.ParticipantId);
        var service = CreateService(repository, participantViewerRepository: participantViewerRepository);

        var result = await service.UpdateParticipantViewersAsync(created.ParticipantId, [viewerId]);

        Assert.True(result);
        Assert.Single(participantViewerRepository.Assignments);
        Assert.Equal(viewerId, participantViewerRepository.Assignments[0].ViewerId);
    }

    private static void AssertFieldError(ParticipantValidationException exception, string field) =>
        Assert.Contains(exception.Errors, e => e.Field == field);

    [Fact]
    public async Task CreateParticipantAsync_LabCodeUsedByAnotherParticipant_Throws()
    {
        var repository = new FakeParticipantRepository();
        var service = CreateService(repository);
        var first = await service.CreateParticipantAsync(ValidActiveParticipant());
        var second = ValidActiveParticipant();
        second.LabCode = first.LabCode;

        var exception = await Assert.ThrowsAsync<ParticipantValidationException>(() => service.CreateParticipantAsync(second));

        AssertFieldError(exception, "LabCode");
    }

    [Fact]
    public async Task UpdateParticipantAsync_KeepingItsOwnLabCode_Succeeds()
    {
        var service = CreateService(new FakeParticipantRepository());
        var created = await service.CreateParticipantAsync(ValidActiveParticipant());
        var changes = ValidActiveParticipant("Renamed Lab");
        changes.LabCode = created.LabCode;

        var updated = await service.UpdateParticipantAsync(created.ParticipantId, changes);

        Assert.Equal("Renamed Lab", updated!.LabName);
    }

    [Fact]
    public async Task UpdateParticipantAsync_LabCodeUsedByAnotherParticipant_Throws()
    {
        var service = CreateService(new FakeParticipantRepository());
        var first = await service.CreateParticipantAsync(ValidActiveParticipant());
        var second = await service.CreateParticipantAsync(ValidActiveParticipant());
        var changes = ValidActiveParticipant();
        changes.LabCode = first.LabCode;

        var exception = await Assert.ThrowsAsync<ParticipantValidationException>(() => service.UpdateParticipantAsync(second.ParticipantId, changes));

        AssertFieldError(exception, "LabCode");
    }

    private static async Task<PTL.Api.Tests.Customer.FakeCustomerRepository> InactiveCustomerAsync(Guid customerId)
    {
        var customers = new PTL.Api.Tests.Customer.FakeCustomerRepository();
        await customers.CreateAsync(new PTL.Core.Customer.Customer { CustomerId = customerId, IsActive = false });
        return customers;
    }

    [Fact]
    public async Task CreateParticipantAsync_ActiveParticipantOfInactiveCustomer_Throws()
    {
        var participant = ValidActiveParticipant();
        var service = CreateService(new FakeParticipantRepository(), customerRepository: await InactiveCustomerAsync(participant.CustomerId));

        var exception = await Assert.ThrowsAsync<ParticipantValidationException>(() => service.CreateParticipantAsync(participant));

        AssertFieldError(exception, "IsActive");
    }

    [Fact]
    public async Task CreateParticipantAsync_InactiveParticipantOfInactiveCustomer_Succeeds()
    {
        var participant = ValidActiveParticipant();
        participant.IsActive = false;
        var service = CreateService(new FakeParticipantRepository(), customerRepository: await InactiveCustomerAsync(participant.CustomerId));

        var created = await service.CreateParticipantAsync(participant);

        Assert.False(created.IsActive);
    }

    [Fact]
    public async Task ReactivateParticipantAsync_InactiveCustomer_Throws()
    {
        var repository = new FakeParticipantRepository();
        var participant = ValidActiveParticipant();
        participant.IsActive = false;
        var created = await repository.CreateAsync(participant);
        var service = CreateService(repository, customerRepository: await InactiveCustomerAsync(participant.CustomerId));

        var exception = await Assert.ThrowsAsync<ParticipantValidationException>(() => service.ReactivateParticipantAsync(created.ParticipantId));

        AssertFieldError(exception, "IsActive");
        Assert.False((await repository.GetByIdAsync(created.ParticipantId))!.IsActive);
    }

    [Fact]
    public async Task DeactivateParticipantAsync_RemovesEveryViewerLink()
    {
        var repository = new FakeParticipantRepository();
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var viewerLinks = new FakeParticipantViewerRepository();
        await viewerLinks.AddAsync(Guid.NewGuid(), Guid.NewGuid(), created.ParticipantId);
        await viewerLinks.AddAsync(Guid.NewGuid(), Guid.NewGuid(), created.ParticipantId);
        var service = CreateService(repository, participantViewerRepository: viewerLinks);

        await service.DeactivateParticipantAsync(created.ParticipantId);

        Assert.Empty(viewerLinks.Assignments);
    }

    [Fact]
    public async Task UpdateParticipantAsync_SetIsActiveFalse_RemovesEveryViewerLink()
    {
        var repository = new FakeParticipantRepository();
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var viewerLinks = new FakeParticipantViewerRepository();
        await viewerLinks.AddAsync(Guid.NewGuid(), Guid.NewGuid(), created.ParticipantId);
        var service = CreateService(repository, participantViewerRepository: viewerLinks);
        var changes = ValidActiveParticipant();
        changes.LabCode = created.LabCode;
        changes.IsActive = false;

        await service.UpdateParticipantAsync(created.ParticipantId, changes);

        Assert.Empty(viewerLinks.Assignments);
    }

    [Fact]
    public async Task UpdateParticipantAsync_StayingActive_KeepsViewerLinks()
    {
        var repository = new FakeParticipantRepository();
        var created = await repository.CreateAsync(ValidActiveParticipant());
        var viewerLinks = new FakeParticipantViewerRepository();
        await viewerLinks.AddAsync(Guid.NewGuid(), Guid.NewGuid(), created.ParticipantId);
        var service = CreateService(repository, participantViewerRepository: viewerLinks);
        var changes = ValidActiveParticipant();
        changes.LabCode = created.LabCode;

        await service.UpdateParticipantAsync(created.ParticipantId, changes);

        Assert.Single(viewerLinks.Assignments);
    }
}
