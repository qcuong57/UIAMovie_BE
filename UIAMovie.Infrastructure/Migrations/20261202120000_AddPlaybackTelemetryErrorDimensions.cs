using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UIAMovie.Infrastructure.Migrations;

public partial class AddPlaybackTelemetryErrorDimensions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<Guid>(
            name: "ContentId",
            table: "PlaybackTelemetryEvents",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid");

        migrationBuilder.AddColumn<string>(
            name: "Browser",
            table: "PlaybackTelemetryEvents",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Device",
            table: "PlaybackTelemetryEvents",
            type: "character varying(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ErrorCode",
            table: "PlaybackTelemetryEvents",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Browser", table: "PlaybackTelemetryEvents");
        migrationBuilder.DropColumn(name: "Device", table: "PlaybackTelemetryEvents");
        migrationBuilder.DropColumn(name: "ErrorCode", table: "PlaybackTelemetryEvents");

        migrationBuilder.AlterColumn<Guid>(
            name: "ContentId",
            table: "PlaybackTelemetryEvents",
            type: "uuid",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
