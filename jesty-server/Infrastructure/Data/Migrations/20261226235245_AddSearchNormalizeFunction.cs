using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jesty.Music.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSearchNormalizeFunction : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION public.jesty_search_normalize(value text)
                RETURNS text
                LANGUAGE sql
                STABLE
                PARALLEL SAFE
                AS $function$
                    SELECT btrim(regexp_replace(
                        regexp_replace(
                            lower(public.unaccent(coalesce(value, ''))),
                            '[^[:alnum:][:space:]]+',
                            '',
                            'g'),
                        '[[:space:]]+',
                        ' ',
                        'g'))
                $function$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS public.jesty_search_normalize(text);");
        }
    }
}
