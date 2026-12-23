using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UIAMovie.Infrastructure.Data;

#nullable disable

namespace UIAMovie.Infrastructure.Migrations;

[DbContext(typeof(MovieDbContext))]
[Migration("20261223140000_AddEmailDeliveryJobs")]
public partial class AddEmailDeliveryJobs : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EmailDeliveryJobs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EventId = table.Column<Guid>(type: "uuid", nullable: false),
                EventType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                Payload = table.Column<string>(type: "text", nullable: false),
                Status = table.Column<string>(type: "text", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SentAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                NextAttemptAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LockedUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_EmailDeliveryJobs", x => x.Id));

        migrationBuilder.CreateIndex("IX_EmailDeliveryJobs_EventId", "EmailDeliveryJobs", "EventId", unique: true);
        migrationBuilder.CreateIndex("IX_EmailDeliveryJobs_SentAtUtc_NextAttemptAtUtc_LockedUntilUtc_CreatedAtUtc",
            "EmailDeliveryJobs", new[] { "SentAtUtc", "NextAttemptAtUtc", "LockedUntilUtc", "CreatedAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("EmailDeliveryJobs");
}
