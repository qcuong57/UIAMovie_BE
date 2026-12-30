using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UIAMovie.Infrastructure.Data;

#nullable disable

namespace UIAMovie.Infrastructure.Migrations;

[DbContext(typeof(MovieDbContext))]
[Migration("20261230100000_AllowDuplicateDisplayNames")]
public partial class AllowDuplicateDisplayNames : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Users_Username",
            table: "Users");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_Users_Username",
            table: "Users",
            column: "Username",
            unique: true);
    }
}
