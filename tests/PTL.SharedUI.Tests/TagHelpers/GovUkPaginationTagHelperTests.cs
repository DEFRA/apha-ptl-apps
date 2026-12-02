using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Razor.TagHelpers;
using PTL.SharedUI.Pagination;
using PTL.SharedUI.TagHelpers;

namespace PTL.SharedUI.Tests.TagHelpers;

public class GovUkPaginationTagHelperTests
{
    // Minimal stub so the tag helper can build page links without a full MVC routing context -
    // just echoes back the requested page/pageSize as a query string.
    private sealed class StubUrlHelper : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new();

        public string? Action(UrlActionContext actionContext)
        {
            var values = actionContext.Values as IDictionary<string, object?>;
            var page = values is not null && values.TryGetValue("page", out var p) ? p : null;
            return $"/Index?page={page}";
        }

        public string? Content(string? contentPath) => contentPath;

        public bool IsLocalUrl(string? url) => true;

        public string? Link(string? routeName, object? values) => null;

        public string? RouteUrl(UrlRouteContext routeContext) => null;
    }

    private sealed class StubUrlHelperFactory : IUrlHelperFactory
    {
        public IUrlHelper GetUrlHelper(ActionContext context) => new StubUrlHelper();
    }

    private static (TagHelperContext Context, TagHelperOutput Output) CreateTagHelperContext(string tagName) =>
        (new TagHelperContext([], new Dictionary<object, object>(), Guid.NewGuid().ToString()),
         new TagHelperOutput(tagName, [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent())));

    private static string Render(PaginationModel model)
    {
        var helper = new GovUkPaginationTagHelper(new StubUrlHelperFactory())
        {
            Model = model,
            ViewContext = new ViewContext()
        };
        var (context, output) = CreateTagHelperContext("govuk-pagination");

        helper.Process(context, output);

        return output.Content.GetContent();
    }

    [Fact]
    public void Process_SinglePage_SuppressesOutput()
    {
        var model = new PaginationModel { CurrentPage = 1, PageSize = 25, TotalRecords = 5 };
        var helper = new GovUkPaginationTagHelper(new StubUrlHelperFactory())
        {
            Model = model,
            ViewContext = new ViewContext()
        };
        var (context, output) = CreateTagHelperContext("govuk-pagination");

        helper.Process(context, output);

        Assert.True(output.IsContentModified);
        Assert.Equal(string.Empty, output.Content.GetContent());
        Assert.Null(output.TagName);
    }

    [Fact]
    public void Process_FirstPage_OmitsPreviousLink()
    {
        var model = new PaginationModel { CurrentPage = 1, PageSize = 10, TotalRecords = 50 };

        var html = Render(model);

        Assert.DoesNotContain("govuk-pagination__prev", html, StringComparison.Ordinal);
        Assert.Contains("govuk-pagination__next", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_LastPage_OmitsNextLink()
    {
        var model = new PaginationModel { CurrentPage = 5, PageSize = 10, TotalRecords = 50 };

        var html = Render(model);

        Assert.Contains("govuk-pagination__prev", html, StringComparison.Ordinal);
        Assert.DoesNotContain("govuk-pagination__next", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_ManyPages_RendersEllipsesAndCurrentPage()
    {
        var model = new PaginationModel { CurrentPage = 5, PageSize = 10, TotalRecords = 200 };

        var html = Render(model);

        Assert.Contains("govuk-pagination__item--ellipses", html, StringComparison.Ordinal);
        Assert.Contains("govuk-pagination__item--current", html, StringComparison.Ordinal);
        Assert.Contains("aria-current=\"page\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_FewPages_RendersAllPageNumbers()
    {
        var model = new PaginationModel { CurrentPage = 2, PageSize = 25, TotalRecords = 100 };

        var html = Render(model);

        Assert.DoesNotContain("govuk-pagination__item--ellipses", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Page 1\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Page 4\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_ManyPagesCurrentPageNearStart_OmitsLeadingEllipsisButKeepsTrailingOne()
    {
        // 20 pages, current=2: start=max(2, 1)=2 (no gap after page 1), end=min(19,3)=3 (gap before page 20).
        var model = new PaginationModel { CurrentPage = 2, PageSize = 10, TotalRecords = 200 };

        var html = Render(model);

        Assert.Single([.. System.Text.RegularExpressions.Regex.Matches(html, "govuk-pagination__item--ellipses")]);
    }

    [Fact]
    public void Process_ManyPagesCurrentPageNearEnd_OmitsTrailingEllipsisButKeepsLeadingOne()
    {
        // 20 pages, current=19: start=max(2,18)=18 (gap after page 1), end=min(19,20)=19 (no gap before page 20).
        var model = new PaginationModel { CurrentPage = 19, PageSize = 10, TotalRecords = 200 };

        var html = Render(model);

        Assert.Single([.. System.Text.RegularExpressions.Regex.Matches(html, "govuk-pagination__item--ellipses")]);
    }
}

public class GovUkPageSizeSelectorTagHelperTests
{
    // Minimal stub so the tag helper can build the form's action without a full MVC routing context.
    private sealed class StubUrlHelper : IUrlHelper
    {
        public ActionContext ActionContext { get; } = new();

        public string? Action(UrlActionContext actionContext) => "/Index";

        public string? Content(string? contentPath) => contentPath;

        public bool IsLocalUrl(string? url) => true;

        public string? Link(string? routeName, object? values) => null;

        public string? RouteUrl(UrlRouteContext routeContext) => null;
    }

    private sealed class StubUrlHelperFactory : IUrlHelperFactory
    {
        public IUrlHelper GetUrlHelper(ActionContext context) => new StubUrlHelper();
    }

    private static (TagHelperContext Context, TagHelperOutput Output) CreateTagHelperContext() =>
        (new TagHelperContext([], new Dictionary<object, object>(), Guid.NewGuid().ToString()),
         new TagHelperOutput("govuk-page-size-selector", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent())));

    private static (TagHelperOutput Output, string Html) Render(PaginationModel model)
    {
        var helper = new GovUkPageSizeSelectorTagHelper(new StubUrlHelperFactory())
        {
            Model = model,
            ViewContext = new ViewContext()
        };
        var (context, output) = CreateTagHelperContext();

        helper.Process(context, output);

        return (output, output.Content.GetContent());
    }

    [Fact]
    public void Process_RendersFormWithHiddenPageAndEveryAvailableSize()
    {
        var model = new PaginationModel { PageSize = 25, RouteValues = new Dictionary<string, object?> { ["searchTerm"] = "foo" } };

        var (output, html) = Render(model);

        Assert.Equal("form", output.TagName);
        Assert.Equal("get", output.Attributes["method"].Value);
        Assert.Equal("/Index", output.Attributes["action"].Value);
        Assert.Contains("""<input type="hidden" name="page" value="1" />""", html, StringComparison.Ordinal);
        Assert.Contains("""<input type="hidden" name="searchTerm" value="foo" />""", html, StringComparison.Ordinal);
        Assert.Contains("""<option value="25" selected>25</option>""", html, StringComparison.Ordinal);
        Assert.Contains("""<option value="10">10</option>""", html, StringComparison.Ordinal);
        Assert.Contains("""<noscript><button class="govuk-button govuk-button--secondary govuk-!-margin-left-2" type="submit">Apply</button></noscript>""", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_CurrentPageSize_IsMarkedSelected()
    {
        var model = new PaginationModel { PageSize = 50 };

        var (_, html) = Render(model);

        Assert.Contains("""<option value="50" selected>""", html, StringComparison.Ordinal);
        Assert.Contains("""<option value="10">""", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_CustomParameterNames_UsesThemForTheHiddenPageInputAndTheDropdown()
    {
        var model = new PaginationModel { PageSize = 15, PageParameter = "ncPage", PageSizeParameter = "ncPageSize" };

        var (_, html) = Render(model);

        Assert.Contains("""<input type="hidden" name="ncPage" value="1" />""", html, StringComparison.Ordinal);
        Assert.Contains("""<select class="govuk-select" id="ncPageSize" name="ncPageSize" aria-describedby="ncPageSize-hint" data-ptl-auto-submit>""", html, StringComparison.Ordinal);
        Assert.Contains("""<span id="ncPageSize-hint" class="govuk-visually-hidden">The page updates when you choose a number</span>""", html, StringComparison.Ordinal);
        Assert.DoesNotContain("onchange", html, StringComparison.Ordinal);
        Assert.Contains("""for="ncPageSize">Items per page</label>""", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"page\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Process_NullRouteValue_RendersEmptyHiddenInputValue()
    {
        var model = new PaginationModel { RouteValues = new Dictionary<string, object?> { ["yearId"] = null } };

        var (_, html) = Render(model);

        Assert.Contains("""<input type="hidden" name="yearId" value="" />""", html, StringComparison.Ordinal);
    }
}

