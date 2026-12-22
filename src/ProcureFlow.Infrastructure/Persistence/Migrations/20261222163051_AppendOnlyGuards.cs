using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProcureFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AppendOnlyGuards : Migration
    {
        private static readonly string[] Tables =
        [
            "AuditEvents", "BudgetLedgerEntries", "Payments", "ApprovalDecisions", "InvoiceMatchResults", "RequisitionSnapshots",
            "QuotationVersions", "QuotationLines"
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER [TR_{table}_AppendOnly] ON [{table}] INSTEAD OF UPDATE, DELETE AS
                    BEGIN
                        SET NOCOUNT ON;
                        THROW 51000, '{table} is append-only.', 1;
                    END
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables) migrationBuilder.Sql($"DROP TRIGGER [TR_{table}_AppendOnly]");
        }
    }
}
