using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UIAMovie.Infrastructure.Migrations;

public partial class AddMediaTitleResolution : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS unaccent;");
        migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm;");
        migrationBuilder.Sql("CREATE OR REPLACE FUNCTION immutable_unaccent(text) RETURNS text LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$ SELECT unaccent('public.unaccent', $1) $$;");
        migrationBuilder.AddColumn<string>("TitleNormalized", "Movies", type: "character varying(200)", nullable: false, computedColumnSql: "immutable_unaccent(lower(\"Title\"))", stored: true);
        migrationBuilder.AddColumn<string>("TitleNormalized", "TvShows", type: "character varying(120)", nullable: false, computedColumnSql: "immutable_unaccent(lower(\"Title\"))", stored: true);
        migrationBuilder.Sql("CREATE INDEX \"IX_Movies_TitleNormalized\" ON \"Movies\" USING gin (\"TitleNormalized\" gin_trgm_ops);");
        migrationBuilder.Sql("CREATE INDEX \"IX_TvShows_TitleNormalized\" ON \"TvShows\" USING gin (\"TitleNormalized\" gin_trgm_ops);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_Movies_TitleNormalized\";");
        migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_TvShows_TitleNormalized\";");
        migrationBuilder.DropColumn("TitleNormalized", "Movies");
        migrationBuilder.DropColumn("TitleNormalized", "TvShows");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS immutable_unaccent(text);");
    }
}
