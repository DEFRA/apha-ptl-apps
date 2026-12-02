using Microsoft.AspNetCore.Html;

namespace PTL.ExternalWeb.ViewSupport;

// GOV.UK ships no sortable-table-header component - this hand-rolled, accessible pattern
// (aria-sort on the th, a visible glyph plus a visually-hidden direction label alongside the
// column link) was duplicated across Scheme/Distribution/Tabulation's Index views; shared here
// instead of a fourth copy.
public static class SortableColumnHelpers
{
    public static string AriaSort(string currentSortBy, string currentSortDir, string column)
    {
        if (currentSortBy != column)
        {
            return "none";
        }

        return currentSortDir == "asc" ? "ascending" : "descending";
    }

    public static IHtmlContent SortIndicator(string currentSortBy, string currentSortDir, string column)
    {
        // Narrator ignores aria-sort, so the link text itself states the current state and what activating it does.
        if (currentSortBy != column)
        {
            return new HtmlString("""<span class="govuk-visually-hidden">, select to sort ascending</span>""");
        }

        var arrow = currentSortDir == "asc" ? " \u25b2" : " \u25bc";
        var direction = currentSortDir == "asc" ? "ascending" : "descending";
        var nextDirection = currentSortDir == "asc" ? "descending" : "ascending";
        return new HtmlString($"""<span aria-hidden="true">{arrow}</span><span class="govuk-visually-hidden">, sorted {direction}, select to sort {nextDirection}</span>""");
    }
}
