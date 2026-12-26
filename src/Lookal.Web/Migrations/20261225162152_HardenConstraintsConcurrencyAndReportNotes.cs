using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lookal.Web.Migrations
{
    /// <inheritdoc />
    public partial class HardenConstraintsConcurrencyAndReportNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reports_ReporterId",
                table: "Reports");

            // Note: PostgreSQL's "xmin" system column already exists on "Transactions"; no ALTER TABLE ADD COLUMN is needed.

            migrationBuilder.AddColumn<string>(
                name: "ResolutionNote",
                table: "Reports",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE \"Ratings\" SET \"Comment\" = left(\"Comment\", 300) WHERE \"Comment\" IS NOT NULL AND length(\"Comment\") > 300;");

            migrationBuilder.AlterColumn<string>(
                name: "Comment",
                table: "Ratings",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(1000)",
                oldMaxLength: 1000,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Transactions_Amount_Min",
                table: "Transactions",
                sql: "\"Amount\" >= 20.00");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Requests_Fee_Min",
                table: "Requests",
                sql: "\"Fee\" >= 20.00");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Requests_ItemBudget_NonNegative",
                table: "Requests",
                sql: "\"ItemBudget\" IS NULL OR \"ItemBudget\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Requests_NoSelfHelper",
                table: "Requests",
                sql: "\"HelperId\" IS NULL OR \"HelperId\" <> \"RequesterId\"");

            migrationBuilder.CreateIndex(
                name: "IX_Reports_ReporterId_TargetType_TargetId",
                table: "Reports",
                columns: new[] { "ReporterId", "TargetType", "TargetId" },
                unique: true,
                filter: "\"Status\" = 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Ratings_NoSelfRate",
                table: "Ratings",
                sql: "\"RaterId\" <> \"RateeId\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Ratings_Stars_Range",
                table: "Ratings",
                sql: "\"Stars\" >= 1 AND \"Stars\" <= 5");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Communities_RadiusKm_Positive",
                table: "Communities",
                sql: "\"RadiusKm\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Blocks_NoSelfBlock",
                table: "Blocks",
                sql: "\"BlockerId\" <> \"BlockedId\"");

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Communities_Name_Lower\" ON \"Communities\" (lower(\"Name\"));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP INDEX IF EXISTS \"IX_Communities_Name_Lower\";");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Transactions_Amount_Min",
                table: "Transactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Requests_Fee_Min",
                table: "Requests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Requests_ItemBudget_NonNegative",
                table: "Requests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Requests_NoSelfHelper",
                table: "Requests");

            migrationBuilder.DropIndex(
                name: "IX_Reports_ReporterId_TargetType_TargetId",
                table: "Reports");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Ratings_NoSelfRate",
                table: "Ratings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Ratings_Stars_Range",
                table: "Ratings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Communities_RadiusKm_Positive",
                table: "Communities");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Blocks_NoSelfBlock",
                table: "Blocks");

            migrationBuilder.DropColumn(
                name: "ResolutionNote",
                table: "Reports");

            migrationBuilder.AlterColumn<string>(
                name: "Comment",
                table: "Ratings",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reports_ReporterId",
                table: "Reports",
                column: "ReporterId");
        }
    }
}
