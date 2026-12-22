using ProcureFlow.Api.Security;
using ProcureFlow.Application.Common;
using ProcureFlow.Application.Identity;
using ProcureFlow.Application.MasterData;
using ProcureFlow.Application.Platform;
using ProcureFlow.Application.Reporting;
using ProcureFlow.Domain.Common;
using ProcureFlow.Domain.Platform;

namespace ProcureFlow.Api.Endpoints;

public static class PlatformEndpoints
{
    public static void MapPlatform(this IEndpointRouteBuilder api)
    {
        api.MapGet("/lookups", (MasterDataService s, CancellationToken ct) => s.LookupsAsync(ct)).WithTags("Master data").Requires(Permissions.LookupsView);
        MapSuppliers(api.MapGroup("/suppliers").WithTags("Suppliers"));
        MapAttachments(api.MapGroup("/attachments").WithTags("Attachments"));
        MapNotifications(api.MapGroup("/notifications").WithTags("Notifications"));
        MapReporting(api);
        MapAdmin(api.MapGroup("/admin").WithTags("Administration"));
    }

    private static void MapSuppliers(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, Guid? categoryId, SupplierService s, CancellationToken ct) => s.ListAsync(list, categoryId, ct)).Requires(Permissions.SuppliersView);
        g.MapGet("/{id:guid}", (Guid id, SupplierService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.SuppliersView);
        g.MapPost("/", async (SaveSupplierRequest r, SupplierService s, CancellationToken ct) =>
        {
            var supplier = await s.CreateAsync(r, ct);
            return Results.Created($"/api/v1/suppliers/{supplier.Id}", supplier);
        }).Requires(Permissions.SuppliersManage);
        g.MapPut("/{id:guid}", (Guid id, SaveSupplierRequest r, SupplierService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.SuppliersManage);
    }

    private static void MapAttachments(RouteGroupBuilder g)
    {
        g.MapGet("/", (AttachmentOwner ownerType, Guid ownerId, AttachmentService s, CancellationToken ct) => s.ListAsync(ownerType, ownerId, ct)).Requires(Permissions.SignedIn);
        // The cookie CSRF check covers this form post, so the framework's own antiforgery token is not used.
        g.MapPost("/", async (AttachmentOwner ownerType, Guid ownerId, IFormFile file, AttachmentService s, CancellationToken ct) =>
        {
            if (file.Length > AttachmentService.MaxBytes) throw Fail.Validation("file", "Files can be up to 10 MB.");
            using var buffer = new MemoryStream((int)file.Length);
            await file.CopyToAsync(buffer, ct);
            return Results.Created((string?)null, await s.UploadAsync(ownerType, ownerId, file.FileName, buffer.ToArray(), ct));
        }).DisableAntiforgery().Requires(Permissions.SignedIn);
        g.MapGet("/{id:guid}/content", async (Guid id, AttachmentService s, CancellationToken ct) =>
        {
            var file = await s.DownloadAsync(id, ct);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }).Requires(Permissions.SignedIn);
        g.MapDelete("/{id:guid}", async (Guid id, AttachmentService s, CancellationToken ct) =>
        {
            await s.DeleteAsync(id, ct);
            return Results.NoContent();
        }).Requires(Permissions.SignedIn);
    }

    private static void MapNotifications(RouteGroupBuilder g)
    {
        g.MapGet("/", ([AsParameters] ListQuery list, NotificationService s, CancellationToken ct) => s.ListAsync(list, ct)).Requires(Permissions.SignedIn);
        g.MapPost("/{id:guid}/read", async (Guid id, NotificationService s, CancellationToken ct) =>
        {
            await s.MarkReadAsync(id, ct);
            return Results.NoContent();
        }).Requires(Permissions.SignedIn);
        g.MapPost("/read-all", async (NotificationService s, CancellationToken ct) =>
        {
            await s.MarkAllReadAsync(ct);
            return Results.NoContent();
        }).Requires(Permissions.SignedIn);
    }

    private static void MapReporting(IEndpointRouteBuilder api)
    {
        api.MapGet("/dashboard", (DateOnly? from, DateOnly? to, Guid? departmentId, DashboardService s, CancellationToken ct) => s.GetAsync(from, to, departmentId, ct))
            .WithTags("Reporting").Requires(Permissions.SignedIn);

        var reports = api.MapGroup("/reports").WithTags("Reporting");
        Report(reports, "spending", (s, f, ct) => s.SpendingAsync(f, ct));
        Report(reports, "supplier-performance", (s, f, ct) => s.SupplierPerformanceAsync(f, ct));
        Report(reports, "cycle-time", (s, f, ct) => s.CycleTimeAsync(f, ct));
        Report(reports, "commitments", (s, f, ct) => s.CommitmentsAsync(f, ct));

        var audit = api.MapGroup("/audit-events").WithTags("Audit");
        audit.MapGet("/", ([AsParameters] ListQuery list, string? entityType, string? action, Guid? entityId, string? correlationId, bool? signIns, AuditQueryService s, CancellationToken ct) =>
            s.ListAsync(list, entityType, action, entityId, correlationId, signIns ?? true, ct)).Requires(Permissions.AuditView);
        audit.MapGet("/entity-types", (AuditQueryService s, CancellationToken ct) => s.EntityTypesAsync(ct)).Requires(Permissions.AuditView);
        audit.MapGet("/export", async ([AsParameters] ListQuery list, string? entityType, string? action, bool? signIns, AuditQueryService s, CancellationToken ct) =>
            Csvfile(await s.ExportAsync(list, entityType, action, signIns ?? true, ct), "audit-events")).Requires(Permissions.AuditView);
    }

    /// <summary>The screen and its CSV export share one query, so both apply the same scope.</summary>
    private static void Report<T>(RouteGroupBuilder g, string name, Func<ReportService, ReportFilter, CancellationToken, Task<IReadOnlyList<T>>> run)
    {
        g.MapGet($"/{name}", ([AsParameters] ReportFilter filter, ReportService s, CancellationToken ct) => run(s, filter, ct)).Requires(Permissions.ReportsView);
        g.MapGet($"/{name}/export", async ([AsParameters] ReportFilter filter, ReportService s, CancellationToken ct) => Csvfile(await run(s, filter, ct), name)).Requires(Permissions.ReportsView);
    }

    private static IResult Csvfile<T>(IReadOnlyList<T> rows, string name) => Results.File(Csv.Write(rows), "text/csv; charset=utf-8", $"{name}.csv");

    private static void MapAdmin(RouteGroupBuilder g)
    {
        g.MapGet("/users", ([AsParameters] ListQuery list, string? role, UserService s, CancellationToken ct) => s.ListAsync(list, role, ct)).Requires(Permissions.AdminManage);
        g.MapGet("/users/{id:guid}", (Guid id, UserService s, CancellationToken ct) => s.GetAsync(id, ct)).Requires(Permissions.AdminManage);
        g.MapPost("/users", (SaveUserRequest r, UserService s, CancellationToken ct) => s.CreateAsync(r, ct)).Requires(Permissions.AdminManage);
        g.MapPut("/users/{id:guid}", (Guid id, SaveUserRequest r, UserService s, CancellationToken ct) => s.UpdateAsync(id, r, ct)).Requires(Permissions.AdminManage);
        g.MapPost("/users/{id:guid}/reset-password", (Guid id, UserService s, CancellationToken ct) => s.ResetPasswordAsync(id, ct)).Requires(Permissions.AdminManage);

        Table<DepartmentDto, SaveDepartmentRequest>(g, "departments", (s, ct) => s.DepartmentsAsync(ct), (s, id, r, ct) => s.SaveDepartmentAsync(id, r, ct));
        Table<CostCentreDto, SaveCostCentreRequest>(g, "cost-centres", (s, ct) => s.CostCentresAsync(ct), (s, id, r, ct) => s.SaveCostCentreAsync(id, r, ct));
        Table<NamedDto, SaveNamedRequest>(g, "categories", (s, ct) => s.CategoriesAsync(ct), (s, id, r, ct) => s.SaveCategoryAsync(id, r, ct));
        Table<NamedDto, SaveNamedRequest>(g, "units", (s, ct) => s.UnitsAsync(ct), (s, id, r, ct) => s.SaveUnitAsync(id, r, ct));
        Table<FiscalYearDto, SaveFiscalYearRequest>(g, "fiscal-years", (s, ct) => s.FiscalYearsAsync(ct), (s, id, r, ct) => s.SaveFiscalYearAsync(id, r, ct));
        Table<ThresholdDto, SaveThresholdRequest>(g, "approval-thresholds", (s, ct) => s.ThresholdsAsync(ct), (s, id, r, ct) => s.SaveThresholdAsync(id, r, ct));
    }

    private static void Table<TDto, TSave>(RouteGroupBuilder g, string name, Func<MasterDataService, CancellationToken, Task<IReadOnlyList<TDto>>> list,
        Func<MasterDataService, Guid?, TSave, CancellationToken, Task<TDto>> save)
    {
        g.MapGet($"/{name}", (MasterDataService s, CancellationToken ct) => list(s, ct)).Requires(Permissions.AdminManage);
        g.MapPost($"/{name}", (TSave request, MasterDataService s, CancellationToken ct) => save(s, null, request, ct)).Requires(Permissions.AdminManage);
        g.MapPut($"/{name}/{{id:guid}}", (Guid id, TSave request, MasterDataService s, CancellationToken ct) => save(s, id, request, ct)).Requires(Permissions.AdminManage);
    }
}
