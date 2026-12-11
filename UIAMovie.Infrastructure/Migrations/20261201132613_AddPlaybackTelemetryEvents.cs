using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UIAMovie.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPlaybackTelemetryEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlaybackTelemetryEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ContentId = table.Column<Guid>(type: "uuid", nullable: false),
                    AnonymousHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceSessionId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    EventKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    WatchSeconds = table.Column<int>(type: "integer", nullable: true),
                    DurationSeconds = table.Column<int>(type: "integer", nullable: true),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_PlaybackTelemetryEvents", x => x.Id));

            migrationBuilder.CreateIndex(
                name: "IX_PlaybackTelemetryEvents_ContentType_ContentId_OccurredAt",
                table: "PlaybackTelemetryEvents",
                columns: new[] { "ContentType", "ContentId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PlaybackTelemetryEvents_EventKey",
                table: "PlaybackTelemetryEvents",
                column: "EventKey",
                unique: true,
                filter: "\"EventKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PlaybackTelemetryEvents_OccurredAt_EventType",
                table: "PlaybackTelemetryEvents",
                columns: new[] { "OccurredAt", "EventType" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "PlaybackTelemetryEvents");
        }
    }
}
