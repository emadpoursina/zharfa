namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;
using Zharfa.Api.Platform;

/// <summary>
/// T045 (spec 003, US3): a source map that names an object outside the connector allowlist, a
/// hard-excluded object, or a view without <c>hostFiltered: false</c> makes the map invalid, and the
/// coordinator's pre-run check refuses the run with <c>source-map-invalid</c> before any read. The
/// real <see cref="SyncPreflight"/> runs against temporary map files; the connection factory counts
/// opens and never connects. No database, no network.
/// </summary>
public class SourceMapGuardTests
{
    private static readonly TimeZoneInfo Tehran = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");

    private static readonly string ExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-source-map.example.json");

    private static readonly string ExampleAllowlistPath =
        Path.Combine(AppContext.BaseDirectory, "example", "purchase-allowlist.example.txt");

    // ---------------------------------------------------------------- refusals

    [Fact]
    public async Task Mapped_object_missing_from_the_allowlist_is_refused_before_any_read()
    {
        var json = ExampleJson();
        Entity(json, "purchaseInvoice")["object"] = "dbo.SimNotOnAllowlist";

        await AssertRefusedBeforeAnyRead(json);
    }

    [Theory]
    [InlineData("dbo.scuUser")]
    [InlineData("dbo.UserRights")]
    [InlineData("dbo.msgInbox")]
    public async Task Hard_excluded_mapped_object_is_refused_before_any_read(string excluded)
    {
        var json = ExampleJson();
        Entity(json, "vendor")["object"] = excluded;

        await AssertRefusedBeforeAnyRead(json);
    }

    [Fact]
    public async Task View_with_host_filtered_true_is_refused_before_any_read()
    {
        var json = ExampleJson();
        var invoice = Entity(json, "purchaseInvoice");
        invoice["kind"] = "view";
        invoice["hostFiltered"] = true;

        await AssertRefusedBeforeAnyRead(json);
    }

    [Fact]
    public async Task View_without_host_filtered_is_refused_before_any_read()
    {
        var json = ExampleJson();
        var invoice = Entity(json, "purchaseInvoice");
        invoice["kind"] = "view";
        invoice.Remove("hostFiltered");

        await AssertRefusedBeforeAnyRead(json);
    }

    // ---------------------------------------------------------------- control

    [Fact]
    public async Task Unchanged_example_map_with_its_allowlist_is_accepted_and_the_run_starts()
    {
        // Control: the refusals above come from the map, not from the test wiring.
        using var map = new TempMap(ExampleJson());
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(map.FilePath, factory);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);
        await coordinator.WaitForActiveRunAsync();

        Assert.IsType<SyncStarted>(outcome);
        Assert.Single(store.Started);
        Assert.Single(worker.Requests);
        // One connect-only reachability probe before the run (no read); the fake worker reads nothing.
        Assert.Equal(1, factory.Opens);
        Assert.False(worker.Requests[0].SourceUnreachable);
    }

    [Fact]
    public async Task Unreachable_source_is_caught_before_the_run_even_after_the_login_check_passed()
    {
        // VerifyReadOnlyLogin=false stands in for a gate that already passed earlier in the process:
        // the probe must still notice that the server does not answer now (laptop off the company network).
        using var map = new TempMap(ExampleJson());
        var factory = new CountingConnectionFactory(unreachable: true);
        var (coordinator, store, worker) = Build(map.FilePath, factory);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);
        await coordinator.WaitForActiveRunAsync();

        Assert.IsType<SyncStarted>(outcome);
        Assert.Equal(1, factory.Opens);
        Assert.Empty(worker.Requests);
        Assert.Contains("شبکه شرکت در دسترس نیست", store.Finished.Single().Error);
    }

    // ---------------------------------------------------------------- helpers

    private static async Task AssertRefusedBeforeAnyRead(JsonObject json)
    {
        using var map = new TempMap(json);
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(map.FilePath, factory);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);

        var rejected = Assert.IsType<SyncRejected>(outcome);
        Assert.Equal("source-map-invalid", rejected.Reason);
        Assert.Empty(store.Started);
        Assert.Empty(worker.Requests); // the runner is the only caller of IMabnaReader; it never starts
        Assert.Equal(0, factory.Opens); // no connection to the source was opened
    }

    // ---------------------------------------------------------------- Phase 8 (spec 010, T030/T031)

    private static readonly string SalesExampleMapPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-source-map.example.json");

    private static readonly string SalesExampleAllowlistPath =
        Path.Combine(AppContext.BaseDirectory, "example", "sales-allowlist.example.txt");

    /// <summary>The purchase example merged with the committed sales example (a full Phase 8 map).</summary>
    private static JsonObject SalesJson()
    {
        var purchase = ExampleJson();
        var sales = JsonNode.Parse(File.ReadAllText(SalesExampleMapPath))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();
        purchase["customerTypes"] = sales["customerTypes"]!.DeepClone();
        return purchase;
    }

    [Fact]
    public async Task Mapped_sales_object_missing_from_the_allowlist_is_refused_before_any_read()
    {
        // The purchase-only example allowlist does not carry the Sim* sales objects.
        var json = SalesJson();
        using var map = new TempMap(json);
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(map.FilePath, factory, salesAllowlist: false);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);

        var rejected = Assert.IsType<SyncRejected>(outcome);
        Assert.Equal("source-map-invalid", rejected.Reason);
        Assert.Empty(store.Started);
        Assert.Equal(0, factory.Opens);
    }

    [Theory]
    [InlineData("dbo.scuSalesSecret")]
    [InlineData("dbo.msgSalesSecret")]
    public async Task Hard_excluded_mapped_sales_object_is_refused_before_any_read(string excluded)
    {
        var json = SalesJson();
        Entity(json, "salesInvoice")["object"] = excluded;
        await AssertRefusedBeforeAnyReadWithSalesAllowlist(json);
    }

    [Fact]
    public async Task Sales_view_with_host_filtered_true_is_refused_before_any_read()
    {
        var json = SalesJson();
        var invoice = Entity(json, "salesInvoice");
        invoice["kind"] = "view";
        invoice["hostFiltered"] = true;
        await AssertRefusedBeforeAnyReadWithSalesAllowlist(json);
    }

    [Fact]
    public async Task Sales_view_without_host_filtered_is_refused_before_any_read()
    {
        var json = SalesJson();
        var line = Entity(json, "salesLine");
        line["kind"] = "view";
        line.Remove("hostFiltered");
        await AssertRefusedBeforeAnyReadWithSalesAllowlist(json);
    }

    [Fact]
    public async Task Demo_mode_accepts_the_committed_sim_example_sales_map()
    {
        // Control: the simulator/demo install uses the committed Sim* map/allowlist and the run starts.
        using var map = new TempMap(SalesJson());
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(map.FilePath, factory, salesAllowlist: true);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);
        await coordinator.WaitForActiveRunAsync();

        Assert.IsType<SyncStarted>(outcome);
        Assert.Single(worker.Requests);
    }

    [Fact]
    public async Task Production_mode_refuses_a_configuration_pointing_at_the_sim_example_objects()
    {
        using var map = new TempMap(SalesJson());
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(map.FilePath, factory, salesAllowlist: true, production: true);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);

        var rejected = Assert.IsType<SyncRejected>(outcome);
        Assert.Equal("source-map-invalid", rejected.Reason);
        Assert.Empty(store.Started);
        Assert.Empty(worker.Requests);
        Assert.Equal(0, factory.Opens);

        // The refusal names the made-up example objects in its map problems (the 503 body carries
        // the reason; the Data sync page lists the problems through the overview source status).
        var check = await ProductionPreflightAsync(map.FilePath);
        Assert.True(check.Refused);
        Assert.Contains(check.MapProblems, problem => problem.Contains("Sim", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Production_mode_skips_candidate_sales_entities_and_reports_the_warning()
    {
        // A production map with candidate sales entities: the run still starts (Release 1 tables
        // sync), the candidate entity is never read, and the preflight surfaces one warning
        // per skipped entity for the Data sync page. The Release 1 entities are confirmed and
        // renamed away from the Sim* example names so only the sales entities stay candidate.
        var json = SalesJson();

        // The optional Sim* example extras (product category, vendor financials) are not part of
        // this production install: drop them so only the renamed purchase + candidate sales entities stay.
        var entities = json["entities"]!.AsObject();
        foreach (var name in new[] { "productCategory", "payableDocument", "payableCheque", "vendorPayment", "paymentAllocation" })
        {
            entities.Remove(name);
        }

        json.Remove("balanceFormula");
        json.Remove("partialPayment");

        foreach (var name in new[] { "vendor", "product", "purchaseInvoice", "purchaseReturn", "purchaseLine" })
        {
            var entity = Entity(json, name);
            entity["object"] = "dbo.Real" + name;
            ConfirmEveryStatus(entity);
        }

        foreach (var name in new[] { "pharmacy", "salesRepresentative", "salesInvoice", "salesReturn", "salesLine", "salesReturnLine", "receivableDocument", "receivableCheque" })
        {
            Entity(json, name)["object"] = "dbo.Real" + name; // statuses stay candidate
        }

        using var renamed = new TempMap(json);
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(renamed.FilePath, factory, allowlist: RealObjectsAllowlist(), production: true);
        var (productionCoordinator, productionStore, productionWorker) = Build(renamed.FilePath, factory, allowlist: RealObjectsAllowlist(), production: true);

        var outcome = await productionCoordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);
        await productionCoordinator.WaitForActiveRunAsync();

        Assert.IsType<SyncStarted>(outcome);
        Assert.Single(productionWorker.Requests);

        // The candidate sales entities resolve to nothing in production: the run never reads them.
        var salesMapping = new SalesMapping(productionWorker.Requests[0].Map, isProduction: true);
        Assert.Null(salesMapping.Pharmacy);
        Assert.Null(salesMapping.SalesInvoice);
        Assert.Null(salesMapping.SalesLine);
        Assert.Null(salesMapping.ReceivableDocument);
        Assert.Null(salesMapping.ReceivableCheque);

        // The preflight surfaces the skipped entities as warnings on the Data sync page.
        var check = await ProductionPreflightAsync(renamed.FilePath);
        Assert.NotEmpty(check.Warnings);
        Assert.Contains(check.Warnings, w => w.Contains("salesInvoice", StringComparison.Ordinal));
        Assert.Contains(check.Warnings, w => w.Contains("salesDiscountBasis", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sales_return_line_sharing_the_release_1_inventory_line_object_is_authorized_in_demo()
    {
        var json = SalesJson();
        json["entities"]!.AsObject()["salesReturnLine"] = new JsonObject
        {
            ["object"] = "dbo.SimInvDocItem",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = new JsonObject { ["column"] = "SimLineId", ["status"] = "candidate" },
            ["documentKey"] = new JsonObject { ["columns"] = new JsonArray("SimDocYear", "SimDocNo", "SimDocSerial"), ["status"] = "candidate" },
            ["productKey"] = new JsonObject { ["column"] = "SimProductId", ["status"] = "candidate" },
            ["quantity"] = new JsonObject { ["column"] = "SimQuantity", ["status"] = "candidate" },
            ["grossAmount"] = new JsonObject
            {
                ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
                ["amountSign"] = "abs",
                ["status"] = "candidate",
            },
            ["lineDiscount"] = new JsonObject { ["column"] = "SimLineDiscount", ["status"] = "candidate" },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        };

        using var map = new TempMap(json);
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(map.FilePath, factory, salesAllowlist: true);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);
        await coordinator.WaitForActiveRunAsync();

        Assert.IsType<SyncStarted>(outcome);
        Assert.Single(worker.Requests);
        var mapping = new SalesMapping(worker.Requests[0].Map, isProduction: false);
        Assert.Equal(worker.Requests[0].Map.PurchaseLine!.Object, mapping.SalesReturnLine!.Object, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Missing_sales_return_line_object_from_the_allowlist_is_refused_before_any_read()
    {
        var json = SalesJson();
        json["entities"]!.AsObject()["salesReturnLine"] = new JsonObject
        {
            ["object"] = "dbo.SimNotOnTheInventoryLineList",
            ["kind"] = "table",
            ["hostFiltered"] = false,
            ["status"] = "candidate",
            ["key"] = new JsonObject { ["column"] = "SimLineId", ["status"] = "candidate" },
            ["documentKey"] = new JsonObject { ["columns"] = new JsonArray("SimDocYear", "SimDocNo", "SimDocSerial"), ["status"] = "candidate" },
            ["grossAmount"] = new JsonObject
            {
                ["multiply"] = new JsonArray("SimQuantity", "SimPrice"),
                ["amountSign"] = "abs",
                ["status"] = "candidate",
            },
            ["change"] = new JsonObject { ["strategy"] = "full" },
        };

        await AssertRefusedBeforeAnyReadWithSalesAllowlist(json);
    }

    /// <summary>Sets every <c>candidate</c> status under the node to <c>confirmed</c> (test helper).</summary>
    private static void ConfirmEveryStatus(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, child) in obj)
                {
                    if (name == "status" && child is JsonValue value && value.TryGetValue<string>(out var status) && status == "candidate")
                    {
                        obj["status"] = "confirmed";
                    }
                    else if (child is not null)
                    {
                        ConfirmEveryStatus(child);
                    }
                }

                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    if (child is not null)
                    {
                        ConfirmEveryStatus(child);
                    }
                }

                break;
        }
    }

    /// <summary>The real preflight in production mode over the given map (warnings surface on Data sync).</summary>
    private static async Task<SyncPreflightResult> ProductionPreflightAsync(string mapPath)
    {
        var sourceOptions = new MabnaSourceOptions
        {
            ConnectionString = "Server=unused.invalid;Database=unused;Integrated Security=true",
            VerifyReadOnlyLogin = false,
            AllowedObjects = RealObjectsAllowlist().ToList(),
        };
        var policy = new MabnaObjectPolicy(MabnaObjectPolicy.LoadEntries(sourceOptions));
        var gate = new MabnaReadOnlyGate(
            new CountingConnectionFactory(), policy, Options.Create(sourceOptions), NullLogger<MabnaReadOnlyGate>.Instance);
        var preflight = new SyncPreflight(
            Options.Create(sourceOptions),
            Options.Create(new MabnaSyncOptions { SourceMapFile = mapPath }),
            policy,
            gate,
            new DataModeOptions(DataModeOptions.Production));
        return await preflight.CheckAsync(probeLogin: false, CancellationToken.None);
    }

    private static string[] RealObjectsAllowlist() =>
        ["dbo.Realvendor", "dbo.Realproduct", "dbo.RealpurchaseInvoice", "dbo.RealpurchaseReturn", "dbo.RealpurchaseLine",
         "dbo.Realpharmacy", "dbo.RealsalesRepresentative", "dbo.RealsalesInvoice", "dbo.RealsalesReturn",
         "dbo.RealsalesLine", "dbo.RealsalesReturnLine", "dbo.RealreceivableDocument", "dbo.RealreceivableCheque"];

    private async Task AssertRefusedBeforeAnyReadWithSalesAllowlist(JsonObject json)
    {
        using var map = new TempMap(json);
        var factory = new CountingConnectionFactory();
        var (coordinator, store, worker) = Build(map.FilePath, factory, salesAllowlist: true);

        var outcome = await coordinator.RequestRunAsync(SyncTrigger.Manual, "admin", CancellationToken.None);

        var rejected = Assert.IsType<SyncRejected>(outcome);
        Assert.Equal("source-map-invalid", rejected.Reason);
        Assert.Empty(store.Started);
        Assert.Empty(worker.Requests);
        Assert.Equal(0, factory.Opens);
    }

    private static JsonObject ExampleJson() =>
        JsonNode.Parse(File.ReadAllText(ExampleMapPath))!.AsObject();

    private static JsonObject Entity(JsonObject json, string name) =>
        json["entities"]!.AsObject()[name]!.AsObject();

    /// <param name="salesAllowlist">Also mount the committed Sim* sales example allowlist (Phase 8).</param>
    /// <param name="allowlist">Explicit allowlist entries; overrides the example files when set.</param>
    /// <param name="production">Build the install in production mode (the Phase 8 production gate).</param>
    private static (SyncCoordinator Coordinator, RecordingStore Store, RecordingWorker Worker) Build(
        string mapPath,
        CountingConnectionFactory factory,
        bool salesAllowlist = false,
        string[]? allowlist = null,
        bool production = false)
    {
        var sourceOptions = new MabnaSourceOptions
        {
            ConnectionString = "Server=unused.invalid;Database=unused;Integrated Security=true",
            VerifyReadOnlyLogin = false,
        };
        if (allowlist is not null)
        {
            sourceOptions.AllowedObjects = allowlist.ToList();
        }
        else
        {
            var entries = MabnaObjectPolicy.LoadEntries(
                new MabnaSourceOptions { AllowlistFile = ExampleAllowlistPath }).ToList();
            if (salesAllowlist)
            {
                entries.AddRange(MabnaObjectPolicy.LoadEntries(
                    new MabnaSourceOptions { AllowlistFile = Path.Combine(AppContext.BaseDirectory, "example", "sales-allowlist.example.txt") }));
            }

            sourceOptions.AllowedObjects = entries;
        }

        var policy = new MabnaObjectPolicy(MabnaObjectPolicy.LoadEntries(sourceOptions));
        var gate = new MabnaReadOnlyGate(factory, policy, Options.Create(sourceOptions), NullLogger<MabnaReadOnlyGate>.Instance);
        var preflight = new SyncPreflight(
            Options.Create(sourceOptions),
            Options.Create(new MabnaSyncOptions { SourceMapFile = mapPath }),
            policy,
            gate,
            new DataModeOptions(production ? DataModeOptions.Production : DataModeOptions.Demo));
        var store = new RecordingStore();
        var worker = new RecordingWorker();
        var coordinator = new SyncCoordinator(
            preflight,
            store,
            worker,
            Options.Create(new SyncOptions { PageSize = 50 }),
            new SyncRuntimeSettings(IsProduction: false, IsDemo: true, EnvironmentName: "Development", Tehran),
            TimeProvider.System,
            NullLogger<SyncCoordinator>.Instance);
        return (coordinator, store, worker);
    }

    /// <summary>Writes a map to a temporary file and deletes it afterwards.</summary>
    private sealed class TempMap : IDisposable
    {
        public TempMap(JsonObject json)
        {
            FilePath = Path.Combine(Path.GetTempPath(), $"zharfa-map-{Guid.NewGuid():N}.json");
            File.WriteAllText(FilePath, json.ToJsonString());
        }

        public string FilePath { get; }

        public void Dispose()
        {
            try
            {
                File.Delete(FilePath);
            }
            catch (IOException)
            {
                // A leftover temp file holds no secrets and no source data.
            }
        }
    }

    /// <summary>Counts connection attempts. Creating a connection is the only way the connector reaches the source.</summary>
    private sealed class CountingConnectionFactory : MabnaConnectionFactory
    {
        private readonly bool _unreachable;

        public CountingConnectionFactory(bool unreachable = false)
            : base(Options.Create(new MabnaSourceOptions { ConnectionString = "Server=unused.invalid;Database=unused;Integrated Security=true" }))
        {
            _unreachable = unreachable;
        }

        public int Opens { get; private set; }

        public override Microsoft.Data.SqlClient.SqlConnection Create()
        {
            Opens++;
            if (_unreachable)
            {
                throw new MabnaSourceUnreachableException();
            }

            throw new InvalidOperationException("unit test: the source is never contacted");
        }
    }

    private sealed class NoopLock : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RecordingStore : ISyncJobStore
    {
        public List<NewSyncJob> Started { get; } = new();

        public List<SyncJobFinish> Finished { get; } = new();

        public Task<SyncStartOutcome> StartAsync(NewSyncJob job, CancellationToken cancellationToken)
        {
            Started.Add(job);
            return Task.FromResult(new SyncStartOutcome(true, 7, new NoopLock()));
        }

        public Task<SyncJobRecord> RecordSkippedAsync(NewSyncJob job, string skipReason, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("not used in these tests");

        public Task FinishAsync(long jobId, SyncJobFinish finish, IReadOnlyList<SyncLogEntry> logs, CancellationToken cancellationToken)
        {
            Finished.Add(finish);
            return Task.CompletedTask;
        }

        public Task<SyncJobRecord?> GetRunningAsync(CancellationToken cancellationToken) => Task.FromResult<SyncJobRecord?>(null);

        public Task<IReadOnlyList<SyncJobRecord>> ListAsync(int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SyncJobRecord>>(Array.Empty<SyncJobRecord>());

        public Task<SyncJobRecord?> GetAsync(long id, CancellationToken cancellationToken) => Task.FromResult<SyncJobRecord?>(null);

        public Task<bool> AnyTableNeedsFullLoadAsync(CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<int> RecoverInterruptedAsync(DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(0);
    }

    private sealed class RecordingWorker : ISyncRunWorker
    {
        public List<SyncRunRequest> Requests { get; } = new();

        public Task<SyncRunResult> RunAsync(SyncRunRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new SyncRunResult(Array.Empty<SyncTableCounts>()));
        }
    }
}
