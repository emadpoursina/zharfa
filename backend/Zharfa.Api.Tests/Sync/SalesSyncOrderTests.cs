namespace Zharfa.Api.Tests.Sync;

using System.Text.Json.Nodes;
using Zharfa.Api.Mabna;
using Zharfa.Api.Mabna.Sync;

/// <summary>
/// T023 (spec 010): the Release 2 logical-table vocabulary and run order, and the optional-entity rule —
/// sales entities absent from the map are skipped so a Release 1-only map syncs unchanged.
/// </summary>
public class SalesSyncOrderTests
{
    [Fact]
    public void The_seven_release2_table_constants_exist()
    {
        Assert.Equal("pharmacy", LogicalTables.Pharmacy);
        Assert.Equal("sales_representative", LogicalTables.SalesRepresentative);
        Assert.Equal("sales_invoice", LogicalTables.SalesInvoice);
        Assert.Equal("sales_return", LogicalTables.SalesReturn);
        Assert.Equal("sales_line", LogicalTables.SalesLine);
        Assert.Equal("sales_return_line", LogicalTables.SalesReturnLine);
        Assert.Equal("receivable_document", LogicalTables.ReceivableDocument);
        Assert.Equal("receivable_cheque", LogicalTables.ReceivableCheque);
    }

    [Fact]
    public void The_release2_order_is_masters_documents_then_dependent_rows()
    {
        Assert.Equal(
            [
                LogicalTables.Pharmacy,
                LogicalTables.SalesRepresentative,
                LogicalTables.SalesInvoice,
                LogicalTables.SalesReturn,
                LogicalTables.ReceivableDocument,
                LogicalTables.SalesLine,
                LogicalTables.SalesReturnLine,
                LogicalTables.ReceivableCheque,
            ],
            LogicalTables.SalesSyncOrder);
    }

    [Fact]
    public void The_release1_order_is_unchanged()
    {
        Assert.Equal(
            [LogicalTables.Vendor, LogicalTables.Product, LogicalTables.Invoice, LogicalTables.Return, LogicalTables.Line],
            LogicalTables.SyncOrder);
    }

    [Fact]
    public void The_release2_names_do_not_collide_with_release1()
    {
        var all = LogicalTables.SyncOrder.Concat(LogicalTables.SalesSyncOrder)
            .Concat([LogicalTables.ProductCategory, LogicalTables.PayableDocument, LogicalTables.PayableCheque,
                     LogicalTables.VendorPayment, LogicalTables.PaymentAllocation])
            .ToList();
        Assert.Equal(all.Count, all.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void A_map_without_sales_entities_yields_no_sales_sources()
    {
        // A Release 1-only map: every sales source is null, so the runner skips every sales table.
        var purchase = SourceMap.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "purchase-source-map.example.json")));
        Assert.True(purchase.IsValid, string.Join("; ", purchase.Problems.Select(p => p.Code)));

        var demo = new SalesMapping(purchase.Map!, isProduction: false);

        Assert.Null(demo.Pharmacy);
        Assert.Null(demo.SalesRepresentative);
        Assert.Null(demo.SalesInvoice);
        Assert.Null(demo.SalesReturn);
        Assert.Null(demo.SalesLine);
        Assert.Null(demo.SalesReturnLine);
        Assert.Null(demo.ReceivableDocument);
        Assert.Null(demo.ReceivableCheque);
        Assert.False(demo.IsSalesDiscountBasisUsable);
        Assert.Null(demo.EffectiveSalesBasis(null));
    }

    [Fact]
    public void A_map_with_unusable_sales_entities_yields_no_sales_sources_in_production()
    {
        // The committed example (all candidate) is unusable in production even when present.
        var purchase = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "purchase-source-map.example.json")))!.AsObject();
        var sales = JsonNode.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "example", "sales-source-map.example.json")))!.AsObject();
        var entities = purchase["entities"]!.AsObject();
        foreach (var (name, entity) in sales["entities"]!.AsObject())
        {
            entities[name] = entity!.DeepClone();
        }

        purchase["salesDiscountBasis"] = sales["salesDiscountBasis"]!.DeepClone();
        purchase["productMaster"] = sales["productMaster"]!.DeepClone();

        var map = SourceMap.Parse(purchase.ToJsonString());
        Assert.True(map.IsValid, string.Join("; ", map.Problems.Select(p => p.Code)));

        var production = new SalesMapping(map.Map!, isProduction: true);
        Assert.Null(production.Pharmacy);
        Assert.Null(production.SalesInvoice);
        Assert.Null(production.SalesLine);

        // The same map in demo mode maps every entity (the simulator install).
        var demo = new SalesMapping(map.Map!, isProduction: false);
        Assert.NotNull(demo.Pharmacy);
        Assert.NotNull(demo.SalesInvoice);
        Assert.NotNull(demo.SalesReturn);
        Assert.NotNull(demo.SalesLine);
        Assert.NotNull(demo.ReceivableDocument);
        Assert.NotNull(demo.ReceivableCheque);
    }

    [Fact]
    public void Sales_headers_map_to_their_doc_type()
    {
        Assert.Equal("invoice", SalesMapping.InvoiceDocType);
        Assert.Equal("return", SalesMapping.ReturnType);
    }
}
