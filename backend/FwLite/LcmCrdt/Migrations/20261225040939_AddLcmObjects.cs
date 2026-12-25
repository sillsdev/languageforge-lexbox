using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LcmCrdt.Migrations
{
    /// <inheritdoc />
    public partial class AddLcmObjects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LcmObject",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ObjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Values = table.Column<string>(type: "jsonb", nullable: false),
                    Alternatives = table.Column<string>(type: "jsonb", nullable: false),
                    References = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LcmObject", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LcmObject_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LcmProjectInfo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ModelVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    CustomFields = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LcmProjectInfo", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LcmProjectInfo_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LcmObject_ObjectId",
                table: "LcmObject",
                column: "ObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_LcmObject_OwnerId",
                table: "LcmObject",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_LcmObject_SnapshotId",
                table: "LcmObject",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LcmProjectInfo_SnapshotId",
                table: "LcmProjectInfo",
                column: "SnapshotId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LcmObject");

            migrationBuilder.DropTable(
                name: "LcmProjectInfo");
        }
    }
}
