using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LcmCrdt.Migrations;

/// <inheritdoc />
public partial class _20261216124754_NativeCommitIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Snapshot only: these indexes already exist, created through the EFCore.ComplexIndexes annotation.
        // migrationBuilder.CreateIndex(
        //     name: "IX_Commits_Checkpoint",
        //     table: "Commits",
        //     columns: new[] { "DateTime", "Counter", "Id" },
        //     filter: "\"IsSnapshotCheckpoint\"");
        //
        // migrationBuilder.CreateIndex(
        //     name: "IX_Commits_DateTime_Counter_Id",
        //     table: "Commits",
        //     columns: new[] { "DateTime", "Counter", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // migrationBuilder.DropIndex(
        //     name: "IX_Commits_Checkpoint",
        //     table: "Commits");
        //
        // migrationBuilder.DropIndex(
        //     name: "IX_Commits_DateTime_Counter_Id",
        //     table: "Commits");
    }
}
