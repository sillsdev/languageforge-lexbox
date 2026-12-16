using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LcmCrdt.Migrations
{
    /// <inheritdoc />
    public partial class RemoveCommitHashChain : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EF's DropColumn rebuilds the table on SQLite, which loses the Commits indexes it only knows via an annotation.
            migrationBuilder.Sql("""ALTER TABLE "Commits" DROP COLUMN "Hash";""");
            migrationBuilder.Sql("""ALTER TABLE "Commits" DROP COLUMN "ParentHash";""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Hash",
                table: "Commits",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ParentHash",
                table: "Commits",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }
    }
}
