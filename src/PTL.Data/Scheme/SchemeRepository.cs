using System.Data;
using Dapper;
using PTL.Core.Scheme;
using PTL.Data.Infrastructure;
using CoreScheme = PTL.Core.Scheme.Scheme;

namespace PTL.Data.Scheme;

public sealed class SchemeRepository(IDbConnectionFactory connectionFactory) : ISchemeRepository
{
    public async Task<CoreScheme?> GetByIdAsync(Guid schemeId, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();

        // spgSchemeBySchemeId returns eleven result sets, in this order: Scheme, SchemeCurrency,
        // Test, TestMethodItem, TestResultItem, CategoryItem, CriterionItem, Tabulation,
        // TabulationTestMethodItem, TabulationTestResultItem, Viewers. Note method items come
        // before result items.
        using var reader = await connection.QueryMultipleAsync(
            "EXEC dbo.spgSchemeBySchemeId @SchemeId",
            new { SchemeId = schemeId });

        var scheme = (await reader.ReadAsync<CoreScheme>()).SingleOrDefault();
        if (scheme is null)
        {
            return null;
        }

        scheme.Prices = reader.IsConsumed ? [] : (await reader.ReadAsync<SchemeCurrencyPrice>()).ToList();
        if (reader.IsConsumed)
        {
            return scheme;
        }

        scheme.Tests = await ReadTestsAsync(reader);
        if (reader.IsConsumed)
        {
            return scheme;
        }

        scheme.Tabulations = await ReadTabulationsAsync(reader);
        return scheme;
    }

    // Test, TestMethodItem, TestResultItem, CategoryItem, CriterionItem result sets, assembled
    // into the Tests tree - split out of GetByIdAsync to keep that method's branching readable.
    private static async Task<List<SchemeTest>> ReadTestsAsync(SqlMapper.GridReader reader)
    {
        var tests = (await reader.ReadAsync<SchemeTest>()).ToList();
        var methodItems = (await reader.ReadAsync<SchemeTestMethodItem>()).ToList();
        var resultItems = (await reader.ReadAsync<SchemeTestResultItem>()).ToList();
        var categories = (await reader.ReadAsync<SchemeCategoryItem>()).ToList();
        var criteria = (await reader.ReadAsync<SchemeCriterionItem>()).ToList();

        foreach (var category in categories)
        {
            category.Criteria = criteria.Where(c => c.CategoryItemId == category.CategoryItemId).OrderBy(c => c.Order).ToList();
        }

        foreach (var test in tests)
        {
            test.MethodItems = methodItems.Where(m => m.TestId == test.TestId).OrderBy(m => m.Order).ToList();
            test.ResultItems = resultItems.Where(r => r.TestId == test.TestId).OrderBy(r => r.Order).ToList();
            test.Categories = categories.Where(c => c.TestId == test.TestId).OrderBy(c => c.Order).ToList();
        }

        return [.. tests.OrderBy(t => t.Order)];
    }

    // Tabulation, TabulationTestMethodItem, TabulationTestResultItem result sets, assembled into
    // the Results Tabulations tree - split out of GetByIdAsync for the same reason as ReadTestsAsync.
    private static async Task<List<SchemeTabulation>> ReadTabulationsAsync(SqlMapper.GridReader reader)
    {
        var tabulations = (await reader.ReadAsync<SchemeTabulation>()).ToList();
        var methodLinks = (await reader.ReadAsync<SchemeTabulationItemLink>()).ToList();
        var resultLinks = (await reader.ReadAsync<SchemeTabulationItemLink>()).ToList();

        foreach (var tabulation in tabulations)
        {
            tabulation.MethodItemLinks = methodLinks.Where(l => l.TabulationId == tabulation.TabulationId).ToList();
            tabulation.ResultItemLinks = resultLinks.Where(l => l.TabulationId == tabulation.TabulationId).ToList();
            tabulation.MethodItemIds = tabulation.MethodItemLinks.Select(l => l.ItemId).ToList();
            tabulation.ResultItemIds = tabulation.ResultItemLinks.Select(l => l.ItemId).ToList();
        }

        return tabulations;
    }

    public async Task<IReadOnlyList<SchemeSummaryEntity>> GetSummariesByYearAsync(int yearId, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();

        return (await connection.QueryAsync<SchemeSummaryEntity>(
            "EXEC dbo.spgSchemeInfoByYearId @YearId",
            new { YearId = yearId })).ToList();
    }

    public async Task<IReadOnlyList<SchemeSummaryEntity>> GetAllSummariesAsync(CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();

        return (await connection.QueryAsync<SchemeSummaryEntity>("EXEC dbo.spgaSchemeInfo")).ToList();
    }

    public async Task<IReadOnlyList<SchemeSummaryEntity>> GetSummariesBySchemeIdAsync(Guid schemeId, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();

        return (await connection.QueryAsync<SchemeSummaryEntity>(
            "EXEC dbo.spgSchemeInfoBySchemeId @SchemeId",
            new { SchemeId = schemeId })).ToList();
    }

    public async Task<IReadOnlyList<SchemeHistoryEntity>> GetHistoryAsync(Guid sharedId, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();

        return (await connection.QueryAsync<SchemeHistoryEntity>(
            "EXEC dbo.spgSchemeInfoBySharedId @SharedId",
            new { SharedId = sharedId })).ToList();
    }

    public async Task<IReadOnlyList<ParticipantSchemeEntity>> GetCommercialSchemesBySsoIdAsync(Guid ssoId, int currentFinancialYear, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();

        return (await connection.QueryAsync<ParticipantSchemeEntity>(
            "EXEC dbo.spgCommercialSchemesBySsoId @SsoId, @CurrentFinancialYear",
            new { SsoId = ssoId, CurrentFinancialYear = currentFinancialYear })).ToList();
    }

    public async Task<IReadOnlyList<ParticipantSchemeEntity>> GetNonCommercialSchemesBySsoIdAsync(Guid ssoId, int currentFinancialYear, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();

        return (await connection.QueryAsync<ParticipantSchemeEntity>(
            "EXEC dbo.spgNonCommercialSchemesBySsoId @SsoId, @CurrentFinancialYear",
            new { SsoId = ssoId, CurrentFinancialYear = currentFinancialYear })).ToList();
    }

    public async Task<CoreScheme> CreateAsync(CoreScheme scheme, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        var db = new Db(connection, null);

        await db.ExecuteAsync(InsertSql, BuildParameters(scheme));
        await SavePricesAsync(db, scheme, []);
        await SaveChildCollectionsAsync(db, scheme, await GetByIdAsync(scheme.SchemeId, cancellationToken), null);
        var created = await GetByIdAsync(scheme.SchemeId, cancellationToken);
        return created ?? throw new InvalidOperationException($"Scheme {scheme.SchemeId} was inserted but could not be re-read.");
    }

    // Legacy Scheme.DataPortal_Update ran in a TransactionScope, so the audit rows and every child write
    // commit together or not at all. What is already stored is read first, on its own connection: the
    // transaction holds locks on the rows it is about to change.
    public async Task<CoreScheme?> UpdateAsync(CoreScheme scheme, SchemeAuditWrite? audit = null, CancellationToken cancellationToken = default)
    {
        var existing = await GetByIdAsync(scheme.SchemeId, cancellationToken);

        using var connection = connectionFactory.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var db = new Db(connection, transaction);

        var rowsAffected = await db.ExecuteAsync(UpdateSql, BuildParameters(scheme));
        if (rowsAffected == 0)
        {
            return null;
        }

        // The spiAudit* procedures copy the stored (old) values, so they run before the writes below.
        if (audit is not null)
        {
            await WriteAuditAsync(db, audit);
        }

        await SavePricesAsync(db, scheme, existing?.Prices ?? []);
        await SaveChildCollectionsAsync(db, scheme, existing, audit);
        transaction.Commit();

        return await GetByIdAsync(scheme.SchemeId, cancellationToken);
    }

    // One connection and, for an update, the transaction every write below joins.
    private readonly record struct Db(IDbConnection Connection, IDbTransaction? Transaction)
    {
        public Task<int> ExecuteAsync(string sql, object? parameters = null) =>
            Connection.ExecuteAsync(sql, parameters, Transaction);
    }

    // Legacy SchemeCurrencyCollection.Update: insert rows that have no id yet, update the rest.
    // There is no spdSchemeCurrency, so a currency link is never deleted. Arguments are bound by
    // name - a positional EXEC would silently depend on the procedure's declaration order.
    // A stored row whose written columns already match is not updated again.
    private static async Task SavePricesAsync(Db db, CoreScheme scheme, IList<SchemeCurrencyPrice> existingPrices)
    {
        var storedById = ById(existingPrices, p => p.SchemeCurrencyId);

        foreach (var price in scheme.Prices)
        {
            var isNew = price.SchemeCurrencyId == Guid.Empty;
            if (isNew)
            {
                price.SchemeCurrencyId = Guid.NewGuid();
            }
            else if (storedById.TryGetValue(price.SchemeCurrencyId, out var stored)
                && stored.CurrencyId == price.CurrencyId
                && ToStoredPrice(stored.Price) == ToStoredPrice(price.Price))
            {
                continue;
            }

            var sql = isNew
                ? "EXEC dbo.spiSchemeCurrency @SchemeCurrencyId = @SchemeCurrencyId, @SchemeId = @SchemeId, @CurrencyId = @CurrencyId, @Price = @Price"
                : "EXEC dbo.spuSchemeCurrency @SchemeCurrencyId = @SchemeCurrencyId, @SchemeId = @SchemeId, @CurrencyId = @CurrencyId, @Price = @Price";

            await db.ExecuteAsync(sql, new
            {
                price.SchemeCurrencyId,
                scheme.SchemeId,
                price.CurrencyId,
                price.Price,
            });
        }
    }

    // spuSchemeCurrency takes decimal(18,2), so that is the precision a stored price is compared at.
    private static decimal ToStoredPrice(decimal price) => Math.Round(price, 2, MidpointRounding.AwayFromZero);

    // Rows are matched by id; a row not found is treated as not stored, so it is written as before.
    private static Dictionary<Guid, T> ById<T>(IEnumerable<T> rows, Func<T, Guid> id) =>
        rows.DistinctBy(id).ToDictionary(id);

    // The Tests and Results Tabulations tabs are staged in the form and written as a unit, in
    // legacy's order: Tests.UpdateNotDelete, then Tabulations.Update, then Tests.UpdateDeleteOnly.
    // Deleting tests last matters because tabulation link rows reference their items.
    private static async Task SaveChildCollectionsAsync(Db db, CoreScheme scheme, CoreScheme? existing, SchemeAuditWrite? audit)
    {
        var existingTests = existing?.Tests ?? [];

        await SaveTestsAsync(db, scheme, existingTests);
        await SaveTabulationsAsync(db, scheme, existing?.Tabulations ?? [], audit);
        await DeleteRemovedAsync(db, scheme, existingTests);
    }

    // Ids are generated client-side when an item is staged (legacy does the same), so a row is
    // new when it is not already present rather than when its id is empty. A stored row is only
    // updated when a column its update procedure writes (type, parent or order) has changed.
    private static async Task SaveTestsAsync(Db db, CoreScheme scheme, IList<SchemeTest> existingTests)
    {
        var storedTests = ById(existingTests, t => t.TestId);
        var stored = new StoredItems(
            ById(existingTests.SelectMany(t => t.ResultItems), i => i.TestResultItemId),
            ById(existingTests.SelectMany(t => t.MethodItems), i => i.TestMethodItemId),
            ById(existingTests.SelectMany(t => t.Categories), c => c.CategoryItemId),
            ById(existingTests.SelectMany(t => t.Categories).SelectMany(c => c.Criteria), c => c.CriterionItemId));

        for (var testIndex = 0; testIndex < scheme.Tests.Count; testIndex++)
        {
            var test = scheme.Tests[testIndex];
            test.SchemeId = scheme.SchemeId;
            test.Order = testIndex + 1;
            if (test.TestId == Guid.Empty)
            {
                test.TestId = Guid.NewGuid();
            }

            var isStored = storedTests.TryGetValue(test.TestId, out var storedTest);
            await UpsertAsync(db, !isStored, isStored && IsChanged(storedTest!, test),
                "EXEC dbo.spiTest @TestId = @TestId, @TestTypeId = @TestTypeId, @SchemeId = @SchemeId, @Order = @Order",
                "EXEC dbo.spuTest @TestId = @TestId, @TestTypeId = @TestTypeId, @SchemeId = @SchemeId, @Order = @Order",
                () => new { test.TestId, test.TestTypeId, test.SchemeId, test.Order });

            await SaveTestChildrenAsync(db, test, stored);
        }
    }

    private sealed record StoredItems(
        Dictionary<Guid, SchemeTestResultItem> ResultItems,
        Dictionary<Guid, SchemeTestMethodItem> MethodItems,
        Dictionary<Guid, SchemeCategoryItem> Categories,
        Dictionary<Guid, SchemeCriterionItem> Criteria);

    private static bool IsChanged(SchemeTest stored, SchemeTest test) =>
        stored.TestTypeId != test.TestTypeId || stored.SchemeId != test.SchemeId || stored.Order != test.Order;

    private static bool IsChanged(SchemeTestResultItem stored, SchemeTestResultItem item) =>
        stored.TestResultItemTypeId != item.TestResultItemTypeId || stored.TestId != item.TestId || stored.Order != item.Order;

    private static bool IsChanged(SchemeTestMethodItem stored, SchemeTestMethodItem item) =>
        stored.TestMethodItemTypeId != item.TestMethodItemTypeId || stored.TestId != item.TestId || stored.Order != item.Order;

    private static bool IsChanged(SchemeTabulation stored, SchemeTabulation tabulation) =>
        stored.SchemeId != tabulation.SchemeId
        || !string.Equals(stored.Name, tabulation.Name, StringComparison.Ordinal)
        || stored.IntendedResultsOnly != tabulation.IntendedResultsOnly
        || stored.SingleParticipantTabulation != tabulation.SingleParticipantTabulation
        || stored.ShowRatings != tabulation.ShowRatings
        || stored.AvailableToParticipants != tabulation.AvailableToParticipants
        || stored.AvailableToViewers != tabulation.AvailableToViewers;

    // Legacy TabulationCollection.Update: upsert each tabulation, reconcile its item links by
    // insert/delete (neither link table has an update procedure), then delete tabulations that
    // are no longer present.
    private static async Task SaveTabulationsAsync(Db db, CoreScheme scheme, IList<SchemeTabulation> existingTabulations, SchemeAuditWrite? audit)
    {
        var storedTabulations = ById(existingTabulations, t => t.TabulationId);

        foreach (var tabulation in scheme.Tabulations)
        {
            tabulation.SchemeId = scheme.SchemeId;
            if (tabulation.TabulationId == Guid.Empty)
            {
                tabulation.TabulationId = Guid.NewGuid();
            }

            var isStored = storedTabulations.TryGetValue(tabulation.TabulationId, out var storedTabulation);
            await UpsertAsync(db, !isStored, isStored && IsChanged(storedTabulation!, tabulation),
                "EXEC dbo.spiTabulation @TabulationId = @TabulationId, @SchemeId = @SchemeId, @Name = @Name, @IntendedResultsOnly = @IntendedResultsOnly, @SingleParticipantTabulation = @SingleParticipantTabulation, @ShowRatings = @ShowRatings, @AvailableToParticipants = @AvailableToParticipants, @AvailableToViewers = @AvailableToViewers",
                "EXEC dbo.spuTabulation @TabulationId = @TabulationId, @SchemeId = @SchemeId, @Name = @Name, @IntendedResultsOnly = @IntendedResultsOnly, @SingleParticipantTabulation = @SingleParticipantTabulation, @ShowRatings = @ShowRatings, @AvailableToParticipants = @AvailableToParticipants, @AvailableToViewers = @AvailableToViewers",
                () => new
                {
                    tabulation.TabulationId,
                    tabulation.SchemeId,
                    tabulation.Name,
                    tabulation.IntendedResultsOnly,
                    tabulation.SingleParticipantTabulation,
                    tabulation.ShowRatings,
                    tabulation.AvailableToParticipants,
                    tabulation.AvailableToViewers,
                });

            var existingLinks = existingTabulations.FirstOrDefault(t => t.TabulationId == tabulation.TabulationId);
            await SyncItemLinksAsync(db, tabulation.TabulationId, tabulation.ResultItemIds, existingLinks?.ResultItemLinks ?? [], audit?.Plan.ResultLinks,
                "EXEC dbo.spdTabulationTestResultItem @TabulationTestResultItemId = @LinkId",
                "EXEC dbo.spiTabulationTestResultItem @TabulationTestResultItemId = @LinkId, @TabulationId = @TabulationId, @TestResultItemId = @ItemId");
            await SyncItemLinksAsync(db, tabulation.TabulationId, tabulation.MethodItemIds, existingLinks?.MethodItemLinks ?? [], audit?.Plan.MethodLinks,
                "EXEC dbo.spdTabulationTestMethodItem @TabulationTestMethodItemId = @LinkId",
                "EXEC dbo.spiTabulationTestMethodItem @TabulationTestMethodItemId = @LinkId, @TabulationId = @TabulationId, @TestMethodItemId = @ItemId");
        }

        var keptTabulations = scheme.Tabulations.Select(t => t.TabulationId).ToHashSet();
        foreach (var removed in existingTabulations.Where(t => !keptTabulations.Contains(t.TabulationId)))
        {
            // spdTabulation cascades to both link tables.
            await db.ExecuteAsync("EXEC dbo.spdTabulation @TabulationId", new { removed.TabulationId });
        }
    }

    // Deletes/inserts a tabulation's item links (TabulationTestResultItem/TabulationTestMethodItem).
    // The delete and insert SQL are complete literal command texts supplied by the caller - this
    // method only chooses between them and binds parameters, so there is no dynamically built SQL.
    private static async Task SyncItemLinksAsync(
        Db db,
        Guid tabulationId,
        IList<Guid> requestedItemIds,
        IList<SchemeTabulationItemLink> existingLinks,
        IReadOnlyList<SchemeTabulationLinkAudit>? plannedLinks,
        string deleteSql,
        string insertSql)
    {
        var requested = requestedItemIds.ToHashSet();

        foreach (var link in existingLinks.Where(l => !requested.Contains(l.ItemId)))
        {
            await db.ExecuteAsync(deleteSql, new { link.LinkId });
        }

        var alreadyLinked = existingLinks.Select(l => l.ItemId).ToHashSet();
        foreach (var itemId in requested.Where(id => !alreadyLinked.Contains(id)))
        {
            // An audited save already wrote this link's audit row under the id chosen when it was planned.
            var linkId = plannedLinks?.FirstOrDefault(l => l.Operation == SchemeAuditOperation.Insert && l.TabulationId == tabulationId && l.ItemId == itemId)?.LinkId ?? Guid.NewGuid();
            await db.ExecuteAsync(insertSql, new { LinkId = linkId, TabulationId = tabulationId, ItemId = itemId });
        }
    }

    private static async Task SaveTestChildrenAsync(Db db, SchemeTest test, StoredItems stored)
    {
        await SaveResultItemsAsync(db, test, stored.ResultItems);
        await SaveMethodItemsAsync(db, test, stored.MethodItems);
        await SaveCategoriesAsync(db, test, stored.Categories, stored.Criteria);
    }

    private static async Task SaveResultItemsAsync(Db db, SchemeTest test, Dictionary<Guid, SchemeTestResultItem> storedItems)
    {
        for (var i = 0; i < test.ResultItems.Count; i++)
        {
            var item = test.ResultItems[i];
            item.TestId = test.TestId;
            item.Order = i + 1;
            if (item.TestResultItemId == Guid.Empty)
            {
                item.TestResultItemId = Guid.NewGuid();
            }

            var isStored = storedItems.TryGetValue(item.TestResultItemId, out var storedItem);
            await UpsertAsync(db, !isStored, isStored && IsChanged(storedItem!, item),
                "EXEC dbo.spiTestResultItem @TestResultItemId = @TestResultItemId, @TestResultItemTypeId = @TestResultItemTypeId, @TestId = @TestId, @Order = @Order",
                "EXEC dbo.spuTestResultItem @TestResultItemId = @TestResultItemId, @TestResultItemTypeId = @TestResultItemTypeId, @TestId = @TestId, @Order = @Order",
                () => new { item.TestResultItemId, item.TestResultItemTypeId, item.TestId, item.Order });
        }
    }

    private static async Task SaveMethodItemsAsync(Db db, SchemeTest test, Dictionary<Guid, SchemeTestMethodItem> storedItems)
    {
        for (var i = 0; i < test.MethodItems.Count; i++)
        {
            var item = test.MethodItems[i];
            item.TestId = test.TestId;
            item.Order = i + 1;
            if (item.TestMethodItemId == Guid.Empty)
            {
                item.TestMethodItemId = Guid.NewGuid();
            }

            var isStored = storedItems.TryGetValue(item.TestMethodItemId, out var storedItem);
            await UpsertAsync(db, !isStored, isStored && IsChanged(storedItem!, item),
                "EXEC dbo.spiTestMethodItem @TestMethodItemId = @TestMethodItemId, @TestMethodItemTypeId = @TestMethodItemTypeId, @TestId = @TestId, @Order = @Order",
                "EXEC dbo.spuTestMethodItem @TestMethodItemId = @TestMethodItemId, @TestMethodItemTypeId = @TestMethodItemTypeId, @TestId = @TestId, @Order = @Order",
                () => new { item.TestMethodItemId, item.TestMethodItemTypeId, item.TestId, item.Order });
        }
    }

    // spuCategoryItem / spuCriterionItem only take the id and the order - the type and parent are
    // fixed at insert time.
    private static async Task SaveCategoriesAsync(
        Db db,
        SchemeTest test,
        Dictionary<Guid, SchemeCategoryItem> storedCategories,
        Dictionary<Guid, SchemeCriterionItem> storedCriteria)
    {
        for (var i = 0; i < test.Categories.Count; i++)
        {
            var category = test.Categories[i];
            category.TestId = test.TestId;
            category.Order = i + 1;
            if (category.CategoryItemId == Guid.Empty)
            {
                category.CategoryItemId = Guid.NewGuid();
            }

            if (!storedCategories.TryGetValue(category.CategoryItemId, out var storedCategory))
            {
                await db.ExecuteAsync(
                    "EXEC dbo.spiCategoryItem @CategoryItemId = @CategoryItemId, @CategoryItemTypeId = @CategoryItemTypeId, @TestId = @TestId, @Order = @Order",
                    new { category.CategoryItemId, category.CategoryItemTypeId, category.TestId, category.Order });
            }
            else if (storedCategory.Order != category.Order)
            {
                await db.ExecuteAsync(
                    "EXEC dbo.spuCategoryItem @CategoryItemId = @CategoryItemId, @Order = @Order",
                    new { category.CategoryItemId, category.Order });
            }

            await SaveCriteriaAsync(db, category, storedCriteria);
        }
    }

    private static async Task SaveCriteriaAsync(Db db, SchemeCategoryItem category, Dictionary<Guid, SchemeCriterionItem> storedCriteria)
    {
        for (var j = 0; j < category.Criteria.Count; j++)
        {
            var criterion = category.Criteria[j];
            criterion.CategoryItemId = category.CategoryItemId;
            criterion.Order = j + 1;
            if (criterion.CriterionItemId == Guid.Empty)
            {
                criterion.CriterionItemId = Guid.NewGuid();
            }

            if (!storedCriteria.TryGetValue(criterion.CriterionItemId, out var storedCriterion))
            {
                await db.ExecuteAsync(
                    "EXEC dbo.spiCriterionItem @CriterionItemId = @CriterionItemId, @CriterionItemTypeId = @CriterionItemTypeId, @CategoryItemId = @CategoryItemId, @Order = @Order",
                    new { criterion.CriterionItemId, criterion.CriterionItemTypeId, criterion.CategoryItemId, criterion.Order });
            }
            else if (storedCriterion.Order != criterion.Order)
            {
                await db.ExecuteAsync(
                    "EXEC dbo.spuCriterionItem @CriterionItemId = @CriterionItemId, @Order = @Order",
                    new { criterion.CriterionItemId, criterion.Order });
            }
        }
    }

    // The insert and update SQL are complete literal command texts supplied by the caller - this
    // method only chooses between them, so there is no dynamically built SQL to flag. A stored row
    // that has not changed is not written.
    private static async Task UpsertAsync(Db db, bool isNew, bool isChanged, string insertSql, string updateSql, Func<object> parameters)
    {
        if (isNew || isChanged)
        {
            await db.ExecuteAsync(isNew ? insertSql : updateSql, parameters());
        }
    }

    private static async Task DeleteRemovedAsync(Db db, CoreScheme scheme, IList<SchemeTest> existingTests)
    {
        var keptTests = scheme.Tests.Select(t => t.TestId).ToHashSet();
        var keptResultItems = scheme.Tests.SelectMany(t => t.ResultItems).Select(i => i.TestResultItemId).ToHashSet();
        var keptMethodItems = scheme.Tests.SelectMany(t => t.MethodItems).Select(i => i.TestMethodItemId).ToHashSet();
        var keptCategories = scheme.Tests.SelectMany(t => t.Categories).Select(c => c.CategoryItemId).ToHashSet();
        var keptCriteria = scheme.Tests.SelectMany(t => t.Categories).SelectMany(c => c.Criteria).Select(c => c.CriterionItemId).ToHashSet();

        foreach (var test in existingTests)
        {
            foreach (var criterion in test.Categories.SelectMany(c => c.Criteria).Where(c => !keptCriteria.Contains(c.CriterionItemId)))
            {
                await db.ExecuteAsync("EXEC dbo.spdCriterionItem @CriterionItemId", new { criterion.CriterionItemId });
            }

            foreach (var category in test.Categories.Where(c => !keptCategories.Contains(c.CategoryItemId)))
            {
                await db.ExecuteAsync("EXEC dbo.spdCategoryItem @CategoryItemId", new { category.CategoryItemId });
            }

            foreach (var item in test.ResultItems.Where(i => !keptResultItems.Contains(i.TestResultItemId)))
            {
                await db.ExecuteAsync("EXEC dbo.spdTestResultItem @TestResultItemId", new { item.TestResultItemId });
            }

            foreach (var item in test.MethodItems.Where(i => !keptMethodItems.Contains(i.TestMethodItemId)))
            {
                await db.ExecuteAsync("EXEC dbo.spdTestMethodItem @TestMethodItemId", new { item.TestMethodItemId });
            }

            if (!keptTests.Contains(test.TestId))
            {
                await db.ExecuteAsync("EXEC dbo.spdTest @TestId", new { test.TestId });
            }
        }
    }

    // Every spiAudit* procedure copies the row's stored (old) values, so these run before any write.
    // Parameters are bound by name; the names are the procedures' own (see ProficiencyTestingDatabase).
    private static async Task WriteAuditAsync(Db db, SchemeAuditWrite audit)
    {
        var plan = audit.Plan;

        foreach (var test in plan.Tests)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditTest @TestId = @Id, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @TestTypeId = @TypeId, @TestTypeIdUpdate = @TypeChanged, @Order = @Order, @OrderUpdate = @OrderChanged, @IsDeleted = @IsDeleted",
                ItemAuditArguments(test, audit));
        }

        foreach (var item in plan.TestMethodItems)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditTestMethodItem @TestMethodItemId = @Id, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @TestMethodItemTypeId = @TypeId, @TestMethodItemTypeIdUpdate = @TypeChanged, @Order = @Order, @OrderUpdate = @OrderChanged, @IsDeleted = @IsDeleted",
                ItemAuditArguments(item, audit));
        }

        foreach (var item in plan.TestResultItems)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditTestResultItem @TestResultItemId = @Id, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @TestResultItemTypeId = @TypeId, @TestResultItemTypeIdUpdate = @TypeChanged, @Order = @Order, @OrderUpdate = @OrderChanged, @IsDeleted = @IsDeleted",
                ItemAuditArguments(item, audit));
        }

        foreach (var category in plan.CategoryItems)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditCategoryItem @CategoryItemId = @Id, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @Order = @Order, @OrderUpdate = @OrderChanged, @CategoryItemTypeId = @TypeId, @IsDeleted = @IsDeleted",
                ItemAuditArguments(category, audit));
        }

        foreach (var criterion in plan.CriterionItems)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditCriterionItem @CriterionItemId = @Id, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @Order = @Order, @OrderUpdate = @OrderChanged, @CriterionItemTypeId = @TypeId, @IsDeleted = @IsDeleted",
                ItemAuditArguments(criterion, audit));
        }

        foreach (var tabulation in plan.Tabulations)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditTabulation @TabulationId = @Id, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @Name = @Name, @NameUpdate = @NameChanged, @IntendedResultsOnly = @IntendedResultsOnly, @IntendedResultsOnlyUpdate = @IntendedResultsOnlyChanged, @IsDeleted = @IsDeleted",
                new
                {
                    tabulation.Id,
                    audit.AuditWho,
                    audit.AuditWhy,
                    tabulation.Name,
                    tabulation.NameChanged,
                    tabulation.IntendedResultsOnly,
                    tabulation.IntendedResultsOnlyChanged,
                    IsDeleted = tabulation.Operation == SchemeAuditOperation.Delete,
                });
        }

        foreach (var link in plan.MethodLinks)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditTabulationTestMethodItem @TabulationTestMethodItemId = @LinkId, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @TabulationId = @TabulationId, @TabulationIdUpdate = 0, @TestMethodItemId = @ItemId, @TestMethodItemIdUpdate = 0, @IsDeleted = @IsDeleted",
                LinkAuditArguments(link, audit));
        }

        foreach (var link in plan.ResultLinks)
        {
            await db.ExecuteAsync(
                "EXEC dbo.spiAuditTabulationTestResultItem @TabulationTestResultItemId = @LinkId, @AuditWho = @AuditWho, @AuditWhy = @AuditWhy, @TabulationId = @TabulationId, @TabulationIdUpdate = 0, @TestResultItemId = @ItemId, @TestResultItemIdUpdate = 0, @IsDeleted = @IsDeleted",
                LinkAuditArguments(link, audit));
        }
    }

    private static object ItemAuditArguments(SchemeItemAudit item, SchemeAuditWrite audit) => new
    {
        item.Id,
        audit.AuditWho,
        audit.AuditWhy,
        item.TypeId,
        item.TypeChanged,
        item.Order,
        item.OrderChanged,
        IsDeleted = item.Operation == SchemeAuditOperation.Delete,
    };

    private static object LinkAuditArguments(SchemeTabulationLinkAudit link, SchemeAuditWrite audit) => new
    {
        link.LinkId,
        audit.AuditWho,
        audit.AuditWhy,
        link.TabulationId,
        link.ItemId,
        IsDeleted = link.Operation == SchemeAuditOperation.Delete,
    };

    private const string InsertSql =
        "EXEC dbo.spiScheme @SchemeId, @SharedId, @YearId, @Identifier, @Name, @ScheduleId, @ScheduleCodeId, @StartDate, @DistributionMonthJan, @DistributionMonthFeb, @DistributionMonthMar, @DistributionMonthApr, @DistributionMonthMay, @DistributionMonthJun, @DistributionMonthJul, @DistributionMonthAug, @DistributionMonthSep, @DistributionMonthOct, @DistributionMonthNov, @DistributionMonthDec, @DistributionAsAvailable, @WeekNumber, @DayOfWeekId, @Deadline, @Pilot, @Accredited, @ComerciallyAvailable, @LimitedSampleAvailability, @NoVLALabs, @CombinedPackaging, @SampleOrigin, @Subcontractor, @NumberOfSamples, @SamplePackingInstructions, @TestConsultant1, @TestConsultant2, @TestConsultant3, @CommentsRequired, @DateOfReceipt, @StorageConditions, @ConditionOnReceipt, @Instructions, @TestConsultantTabulationId, @UseExternalReference, @LastModified, @StoreRatings, @Assessor1, @Assessor2, @Assessor3, @Assessor4, @RequiresAssessment, @StandardTabulationText, @Postage, @CustomsDocumentDescription, @CustomsDocumentVolume, @DataConsentDeclarationActive, @DataConsentDeclarationText";

    private const string UpdateSql =
        "EXEC dbo.spuScheme @SchemeId, @SharedId, @YearId, @Identifier, @Name, @ScheduleId, @ScheduleCodeId, @StartDate, @DistributionMonthJan, @DistributionMonthFeb, @DistributionMonthMar, @DistributionMonthApr, @DistributionMonthMay, @DistributionMonthJun, @DistributionMonthJul, @DistributionMonthAug, @DistributionMonthSep, @DistributionMonthOct, @DistributionMonthNov, @DistributionMonthDec, @DistributionAsAvailable, @WeekNumber, @DayOfWeekId, @Deadline, @Pilot, @Accredited, @ComerciallyAvailable, @LimitedSampleAvailability, @NoVLALabs, @CombinedPackaging, @SampleOrigin, @Subcontractor, @NumberOfSamples, @SamplePackingInstructions, @TestConsultant1, @TestConsultant2, @TestConsultant3, @CommentsRequired, @DateOfReceipt, @StorageConditions, @ConditionOnReceipt, @Instructions, @TestConsultantTabulationId, @UseExternalReference, @LastModified, @StoreRatings, @Assessor1, @Assessor2, @Assessor3, @Assessor4, @RequiresAssessment, @StandardTabulationText, @Postage, @CustomsDocumentDescription, @CustomsDocumentVolume, @DataConsentDeclarationActive, @DataConsentDeclarationText";

    private static DynamicParameters BuildParameters(CoreScheme scheme)
    {
        var parameters = new DynamicParameters();
        parameters.Add("@SchemeId", scheme.SchemeId);
        parameters.Add("@SharedId", scheme.SharedId);
        parameters.Add("@YearId", scheme.YearId);
        parameters.Add("@Identifier", scheme.Identifier);
        parameters.Add("@Name", scheme.Name);
        parameters.Add("@ScheduleId", scheme.ScheduleId);
        parameters.Add("@ScheduleCodeId", scheme.ScheduleCodeId);
        parameters.Add("@StartDate", scheme.StartDate);
        parameters.Add("@DistributionMonthJan", scheme.DistributionMonthJan);
        parameters.Add("@DistributionMonthFeb", scheme.DistributionMonthFeb);
        parameters.Add("@DistributionMonthMar", scheme.DistributionMonthMar);
        parameters.Add("@DistributionMonthApr", scheme.DistributionMonthApr);
        parameters.Add("@DistributionMonthMay", scheme.DistributionMonthMay);
        parameters.Add("@DistributionMonthJun", scheme.DistributionMonthJun);
        parameters.Add("@DistributionMonthJul", scheme.DistributionMonthJul);
        parameters.Add("@DistributionMonthAug", scheme.DistributionMonthAug);
        parameters.Add("@DistributionMonthSep", scheme.DistributionMonthSep);
        parameters.Add("@DistributionMonthOct", scheme.DistributionMonthOct);
        parameters.Add("@DistributionMonthNov", scheme.DistributionMonthNov);
        parameters.Add("@DistributionMonthDec", scheme.DistributionMonthDec);
        parameters.Add("@DistributionAsAvailable", scheme.DistributionAsAvailable);
        parameters.Add("@WeekNumber", scheme.WeekNumber);
        parameters.Add("@DayOfWeekId", scheme.DayOfWeekId);
        parameters.Add("@Deadline", scheme.Deadline);
        parameters.Add("@Pilot", scheme.Pilot);
        parameters.Add("@Accredited", scheme.Accredited);
        parameters.Add("@ComerciallyAvailable", scheme.ComerciallyAvailable);
        parameters.Add("@LimitedSampleAvailability", scheme.LimitedSampleAvailability);
        parameters.Add("@NoVLALabs", scheme.NoVLALabs);
        parameters.Add("@CombinedPackaging", scheme.CombinedPackaging);
        parameters.Add("@SampleOrigin", scheme.SampleOrigin);
        parameters.Add("@Subcontractor", scheme.Subcontractor);
        parameters.Add("@NumberOfSamples", scheme.NumberOfSamples);
        parameters.Add("@SamplePackingInstructions", scheme.SamplePackingInstructions);
        parameters.Add("@TestConsultant1", scheme.TestConsultant1);
        parameters.Add("@TestConsultant2", scheme.TestConsultant2);
        parameters.Add("@TestConsultant3", scheme.TestConsultant3);
        parameters.Add("@CommentsRequired", scheme.CommentsRequired);
        parameters.Add("@DateOfReceipt", scheme.DateOfReceipt);
        parameters.Add("@StorageConditions", scheme.StorageConditions);
        parameters.Add("@ConditionOnReceipt", scheme.ConditionOnReceipt);
        parameters.Add("@Instructions", scheme.Instructions);
        parameters.Add("@TestConsultantTabulationId", scheme.TestConsultantTabulationId);
        parameters.Add("@UseExternalReference", scheme.UseExternalReference);
        parameters.Add("@LastModified", scheme.LastModified);
        parameters.Add("@StoreRatings", scheme.StoreRatings);
        parameters.Add("@Assessor1", scheme.Assessor1);
        parameters.Add("@Assessor2", scheme.Assessor2);
        parameters.Add("@Assessor3", scheme.Assessor3);
        parameters.Add("@Assessor4", scheme.Assessor4);
        parameters.Add("@RequiresAssessment", scheme.RequiresAssessment);
        parameters.Add("@StandardTabulationText", scheme.StandardTabulationText);
        parameters.Add("@Postage", scheme.Postage);
        parameters.Add("@CustomsDocumentDescription", scheme.CustomsDescription);
        parameters.Add("@CustomsDocumentVolume", scheme.CustomsVolume);
        parameters.Add("@DataConsentDeclarationActive", scheme.DataConsentDeclarationActive);
        parameters.Add("@DataConsentDeclarationText", scheme.DataConsentDeclarationText);
        return parameters;
    }
}
