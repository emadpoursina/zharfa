namespace Zharfa.Api.Tests.Security;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Zharfa.Api.Security;

/// <summary>
/// T055 (SC-002, research R2, contracts/api.md §0): every controller action that answers an HTTP verb must carry the
/// policy the contract names. Reflection over the API assembly; a new endpoint without a policy, or with a different
/// one, fails this suite. Pure: no server, no database. Phase 6 (T044) adds the financial history/outstanding and
/// export twins: the document routes need `vendor.financials` alone, the export twins need it **and** `export`
/// (dual check, same as the purchasing exports). Purchasing must not appear on any action whose policy set contains
/// `vendor.financials`, and Admin must not pass `vendor.financials` (asserted below).
/// </summary>
public class PermissionMatrixTests
{
    private const string SignedIn = "signed-in";
    private const string Anonymous = "anonymous";

    /// <summary>
    /// Expected effective requirements per action, keyed <c>Controller.Action</c>, mirroring contracts/api.md §0.
    /// <c>signed-in</c> is a plain <c>[Authorize]</c>; <c>anonymous</c> is <c>[AllowAnonymous]</c>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string[]> Expected = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["AuthController.Login"] = [Anonymous],
        ["AuthController.Logout"] = [Anonymous],
        ["AuthController.Me"] = [SignedIn],
        ["AuthController.ChangePassword"] = [SignedIn],
        ["SystemStatusController.GetStatus"] = [SignedIn],

        ["OverviewController.Purchasing"] = [Permissions.Overview],
        ["InventoryController.GetAlerts"] = [Permissions.Overview],
        ["MetaController.GetCategories"] = [Permissions.Overview],
        ["ReceivablesController.GetSummary"] = [Permissions.Overview],
        ["ReceivablesController.GetRows"] = [Permissions.Overview],
        ["SalesController.GetOverview"] = [Permissions.Overview],
        ["SalesController.GetLines"] = [Permissions.Overview],

        ["PurchasingReportsController.Report"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.ReportPrint"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.ReportExport"] = [Permissions.PurchasingReports, Permissions.Export],
        ["PurchasingReportsController.Documents"] = [Permissions.PurchasingReports, Permissions.PurchasingTransactions],
        ["PurchasingReportsController.DocumentsPrint"] = [Permissions.PurchasingReports, Permissions.PurchasingTransactions],
        ["PurchasingReportsController.DocumentsExport"] = [Permissions.PurchasingReports, Permissions.PurchasingTransactions, Permissions.Export],
        ["PurchasingReportsController.DocumentLines"] = [Permissions.PurchasingReports, Permissions.PurchasingTransactions],
        ["PurchasingReportsController.Lookup"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.Vendors"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.VendorsPrint"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.VendorsExport"] = [Permissions.PurchasingReports, Permissions.Export],
        ["PurchasingReportsController.VendorProfile"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.VendorProfileExport"] = [Permissions.PurchasingReports, Permissions.Export],
        ["PurchasingReportsController.VendorCompare"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.VendorComparePrint"] = [Permissions.PurchasingReports],
        ["PurchasingReportsController.VendorCompareExport"] = [Permissions.PurchasingReports, Permissions.Export],

        ["VendorFinancialsController.Summary"] = [Permissions.VendorFinancials],
        ["VendorFinancialsController.SummaryPrint"] = [Permissions.VendorFinancials],
        ["VendorFinancialsController.SummaryExport"] = [Permissions.VendorFinancials, Permissions.Export],
        ["VendorFinancialsController.Vendor"] = [Permissions.VendorFinancials],
        ["VendorFinancialsController.History"] = [Permissions.VendorFinancials],
        ["VendorFinancialsController.HistoryExport"] = [Permissions.VendorFinancials, Permissions.Export],
        ["VendorFinancialsController.Outstanding"] = [Permissions.VendorFinancials],
        ["VendorFinancialsController.OutstandingExport"] = [Permissions.VendorFinancials, Permissions.Export],
        ["VendorFinancialsController.PurchasesVsPaymentsExport"] = [Permissions.VendorFinancials, Permissions.Export],

        ["SavedReportsController.List"] = [Permissions.PurchasingReports],
        ["SavedReportsController.Create"] = [Permissions.PurchasingReports],
        ["SavedReportsController.Get"] = [Permissions.PurchasingReports],
        ["SavedReportsController.Open"] = [Permissions.PurchasingReports],
        ["SavedReportsController.Delete"] = [Permissions.PurchasingReports],
        ["SavedReportsController.Export"] = [Permissions.PurchasingReports, Permissions.Export],

        ["AiController.Chat"] = [Permissions.AiQuery],
        ["AiController.VisualExport"] = [Permissions.AiQuery, Permissions.Export],
        ["AiDemoController.Chat"] = [Permissions.AiQuery],

        ["AiAdminController.GetStatus"] = [Permissions.Admin],
        ["AiAdminController.Test"] = [Permissions.Admin],
        ["AiAdminController.SetCloud"] = [Permissions.Admin],
        ["AiAdminController.SaveProvider"] = [Permissions.Admin],
        ["AiAdminController.SaveCloudKey"] = [Permissions.Admin],
        ["AiAdminController.DeleteCloudKey"] = [Permissions.Admin],
        ["AiAdminController.ListModels"] = [Permissions.Admin],

        ["AdminController.GetProviderStatus"] = [Permissions.Admin],
        ["AdminController.GetReconciliation"] = [Permissions.Admin],
        ["SyncAdminController.Run"] = [Permissions.Admin],
        ["SyncAdminController.Jobs"] = [Permissions.Admin],
        ["SyncAdminController.Job"] = [Permissions.Admin],
        ["BackupsAdminController.List"] = [Permissions.Admin],
        ["BackupsAdminController.Create"] = [Permissions.Admin],
        ["UsersAdminController.GetRoles"] = [Permissions.Admin],
        ["UsersAdminController.ListUsers"] = [Permissions.Admin],
        ["UsersAdminController.CreateUser"] = [Permissions.Admin],
        ["UsersAdminController.ChangeRole"] = [Permissions.Admin],
        ["UsersAdminController.ResetPassword"] = [Permissions.Admin],
        ["UsersAdminController.Deactivate"] = [Permissions.Admin],
        ["UsersAdminController.Reactivate"] = [Permissions.Admin],
        ["UsersAdminController.Unlock"] = [Permissions.Admin],
        ["AuditLogController.Actions"] = [Permissions.Admin],
        ["AuditLogController.List"] = [Permissions.Admin],
        ["DataQualityController.Get"] = [Permissions.Admin],
    };

    public static IEnumerable<object[]> RoleCases() => Roles.All.Select(role => new object[] { role });

    [Fact]
    public void Every_endpoint_carries_exactly_the_policy_the_contract_names()
    {
        var actual = ActualEndpoints();
        var expected = Expected.ToDictionary(pair => pair.Key, pair => pair.Value.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

        var missing = expected.Keys.Except(actual.Keys, StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal).ToList();
        var unexpected = actual.Keys.Except(expected.Keys, StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal).ToList();
        var mismatched = expected.Keys
            .Intersect(actual.Keys, StringComparer.Ordinal)
            .Where(key => !expected[key].SetEquals(actual[key]))
            .OrderBy(key => key, StringComparer.Ordinal)
            .Select(key => $"{key}: expected [{string.Join(", ", expected[key].OrderBy(p => p, StringComparer.Ordinal))}] " +
                           $"actual [{string.Join(", ", actual[key].OrderBy(p => p, StringComparer.Ordinal))}]")
            .ToList();

        Assert.Empty(missing.Select(key => "missing endpoint: " + key));
        Assert.Empty(unexpected.Select(key => "endpoint without a contract entry: " + key));
        Assert.Empty(mismatched);
    }

    [Fact]
    public void No_endpoint_is_left_without_a_requirement()
    {
        var unprotected = ActualEndpoints()
            .Where(pair => pair.Value.Count == 0 || pair.Value.Any(requirement => requirement.StartsWith("roles:", StringComparison.Ordinal)))
            .Select(pair => pair.Key)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();

        Assert.Empty(unprotected);
    }

    [Fact]
    public void Purchasing_may_call_no_action_that_needs_admin_or_vendor_financials()
    {
        var reachable = ReachableBy(Roles.Purchasing)
            .Where(pair => pair.Value.Contains(Permissions.Admin) || pair.Value.Contains(Permissions.VendorFinancials))
            .Select(pair => pair.Key)
            .ToList();

        Assert.Empty(reachable);
    }

    [Fact]
    public void Admin_may_call_no_vendor_financials_action()
    {
        var reachable = ReachableBy(Roles.Admin)
            .Where(pair => pair.Value.Contains(Permissions.VendorFinancials))
            .Select(pair => pair.Key)
            .ToList();

        Assert.Empty(reachable);
    }

    [Fact]
    public void Non_admins_may_call_no_ai_admin_action()
    {
        foreach (var role in new[] { Roles.Management, Roles.Purchasing, Roles.Finance })
        {
            var reachable = ReachableBy(role)
                .Where(pair => pair.Key.StartsWith("AiAdminController.", StringComparison.Ordinal))
                .Select(pair => pair.Key)
                .ToList();

            Assert.Empty(reachable);
        }
    }

    [Fact]
    public void Admin_may_call_no_ai_query_action()
    {
        var reachable = ReachableBy(Roles.Admin)
            .Where(pair => pair.Value.Contains(Permissions.AiQuery))
            .Select(pair => pair.Key)
            .ToList();

        Assert.Empty(reachable);
    }

    [Fact]
    public void Purchasing_may_call_ai_chat_but_not_ai_admin()
    {
        var reachable = ReachableBy(Roles.Purchasing);

        Assert.True(reachable.ContainsKey("AiController.Chat"));
        Assert.False(reachable.ContainsKey("AiAdminController.GetStatus"));
        Assert.False(reachable.ContainsKey("AiAdminController.Test"));
        Assert.False(reachable.ContainsKey("AiAdminController.SetCloud"));
    }

    [Theory]
    [MemberData(nameof(RoleCases))]
    public void Every_role_reaches_at_least_the_signed_in_profile_endpoints(string role)
    {
        var reachable = ReachableBy(role);

        Assert.True(reachable.ContainsKey("AuthController.Me"));
        Assert.True(reachable.ContainsKey("SystemStatusController.GetStatus"));
    }

    /// <summary>The endpoints a role may call: every requirement is <c>signed-in</c>, <c>anonymous</c> or held by the role.</summary>
    private static Dictionary<string, HashSet<string>> ReachableBy(string role)
    {
        return ActualEndpoints()
            .Where(pair => pair.Value.All(requirement =>
                requirement is SignedIn or Anonymous || RolePermissions.Has(role, requirement)))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    /// <summary>Every public action with an HTTP verb attribute, keyed <c>Controller.Action</c>, with its effective requirements.</summary>
    private static Dictionary<string, HashSet<string>> ActualEndpoints()
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var controllers = typeof(Zharfa.Api.Controllers.AuthController).Assembly
            .GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && type.IsPublic && typeof(ControllerBase).IsAssignableFrom(type));

        foreach (var controller in controllers)
        {
            var classAuthorize = controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
            var classAllowsAnonymous = controller.IsDefined(typeof(AllowAnonymousAttribute), inherit: true);

            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!method.GetCustomAttributes<HttpMethodAttribute>(inherit: true).Any())
                {
                    continue;
                }

                var requirements = new HashSet<string>(StringComparer.Ordinal);
                if (classAllowsAnonymous || method.IsDefined(typeof(AllowAnonymousAttribute), inherit: true))
                {
                    requirements.Add(Anonymous);
                }

                var authorize = classAuthorize.Concat(method.GetCustomAttributes<AuthorizeAttribute>(inherit: true));
                foreach (var attribute in authorize)
                {
                    requirements.Add(attribute.Roles is null ? attribute.Policy ?? SignedIn : "roles:" + attribute.Roles);
                }

                result[$"{controller.Name}.{method.Name}"] = requirements;
            }
        }

        return result;
    }
}

// ---- Phase 8 (spec 010, T043): the sales section rides the existing Overview permission ----

public class Phase8SalesPermissionTests
{
    [Fact]
    public void No_new_permission_or_role_was_added_for_sales()
    {
        // Phase 8 adds no role or permission: the Overview sales section is guarded by the existing
        // Permissions.Overview, and the Sales role arrives only in Phase 11 (FR-024, FR-025).
        Assert.Equal(
            ["admin", "ai.query", "export", "overview", "purchasing.reports", "purchasing.transactions", "vendor.financials"],
            typeof(Permissions).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Select(field => (string)field.GetValue(null)!)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToList());

        Assert.Equal(
            ["admin", "finance", "management", "purchasing"],
            typeof(Roles).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Select(field => (string)field.GetValue(null)!)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToList());
    }

    [Fact]
    public void The_overview_sales_section_needs_no_new_endpoint()
    {
        // The sales figures are an additive field of GET /api/overview/purchasing; the matrix above
        // fails any endpoint that appears without a contract entry, so proving the sales data rides
        // the Overview action is the same as proving no new action exists.
        var overviewActions = typeof(Zharfa.Api.Controllers.OverviewController)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .ToList();

        Assert.Equal(["Purchasing"], overviewActions);
        var authorize = typeof(Zharfa.Api.Controllers.OverviewController)
            .GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(authorize);
        Assert.Equal(Permissions.Overview, authorize.Policy);
    }

    [Fact]
    public void The_release1_role_permission_sets_are_unchanged()
    {
        // FR-025: the Overview stays visible to every role that holds the existing Overview
        // permission, and the Phase 8 sales section adds no new grant or denial. The Release 1
        // sets (all four roles hold the Overview) are therefore asserted verbatim.
        Assert.True(RolePermissions.Has(Roles.Management, Permissions.Overview));
        Assert.True(RolePermissions.Has(Roles.Admin, Permissions.Overview));
        Assert.True(RolePermissions.Has(Roles.Purchasing, Permissions.Overview));
        Assert.True(RolePermissions.Has(Roles.Finance, Permissions.Overview));
        Assert.False(RolePermissions.Has(null, Permissions.Overview));
        Assert.False(RolePermissions.Has("unknown-role", Permissions.Overview));

        // The admin-only pages stay admin-only (Data sync and Data quality).
        Assert.True(RolePermissions.Has(Roles.Admin, Permissions.Admin));
        Assert.False(RolePermissions.Has(Roles.Management, Permissions.Admin));
        Assert.False(RolePermissions.Has(Roles.Purchasing, Permissions.Admin));
        Assert.False(RolePermissions.Has(Roles.Finance, Permissions.Admin));
    }
}
