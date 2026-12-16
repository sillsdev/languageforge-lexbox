using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LcmCrdt.Migrations;

/// <inheritdoc />
public partial class _20261216124754_NativeCommitIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Snapshot only: these indexes already exist, created via the EFCore.ComplexIndexes annotation in AddNewCommitsIndex and HarmonyCheckpointsAndModelVersions.
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
