using System.ComponentModel.DataAnnotations;
using PTL.InternalWeb.Features.SystemAdministration;

namespace PTL.InternalWeb.Tests.Features.SystemAdministration;

// Legacy ManageViewers.aspx / ManageExternalTCs.aspx limit the textboxes to 50 (name, department) and 150 (email).
public class ManagementViewModelLengthTests
{
    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    private static string Email(int length) => new string('a', length - 12) + "@example.com";

    [Theory]
    [InlineData(51, 100, false)]
    [InlineData(50, 150, true)]
    [InlineData(50, 151, false)]
    public void ViewerAdd_EnforcesLegacyLengths(int nameLength, int emailLength, bool expectedValid)
    {
        var model = new ViewerAddViewModel { Name = new string('n', nameLength), Email = Email(Math.Max(emailLength, 13)) };

        Assert.Equal(expectedValid, Validate(model).Count == 0);
    }

    [Theory]
    [InlineData(51, 100, false)]
    [InlineData(50, 150, true)]
    [InlineData(50, 151, false)]
    public void ViewerEdit_EnforcesLegacyLengths(int nameLength, int emailLength, bool expectedValid)
    {
        var model = new ViewerEditViewModel { Name = new string('n', nameLength), Email = Email(Math.Max(emailLength, 13)) };

        Assert.Equal(expectedValid, Validate(model).Count == 0);
    }

    [Theory]
    [InlineData(51, 50, 100, false)]
    [InlineData(50, 51, 100, false)]
    [InlineData(50, 50, 150, true)]
    [InlineData(50, 50, 151, false)]
    public void ExternalTestConsultantAdd_EnforcesLegacyLengths(int nameLength, int departmentLength, int emailLength, bool expectedValid)
    {
        var model = new ExternalTestConsultantAddViewModel
        {
            Name = new string('n', nameLength),
            Department = new string('d', departmentLength),
            Email = Email(Math.Max(emailLength, 13))
        };

        Assert.Equal(expectedValid, Validate(model).Count == 0);
    }

    [Theory]
    [InlineData(51, 50, 100, false)]
    [InlineData(50, 51, 100, false)]
    [InlineData(50, 50, 150, true)]
    [InlineData(50, 50, 151, false)]
    public void ExternalTestConsultantEdit_EnforcesLegacyLengths(int nameLength, int departmentLength, int emailLength, bool expectedValid)
    {
        var model = new ExternalTestConsultantEditViewModel
        {
            Name = new string('n', nameLength),
            Department = new string('d', departmentLength),
            Email = Email(Math.Max(emailLength, 13))
        };

        Assert.Equal(expectedValid, Validate(model).Count == 0);
    }
}
