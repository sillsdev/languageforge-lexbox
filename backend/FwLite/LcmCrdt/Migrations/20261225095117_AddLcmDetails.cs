using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LcmCrdt.Migrations
{
    /// <inheritdoc />
    public partial class AddLcmDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Details",
                table: "Sense",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Details",
                table: "ExampleSentence",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Details",
                table: "Entry",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Allomorph",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Allomorph", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Allomorph_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "EntryReference",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EntryReference", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EntryReference_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Etymology",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Etymology", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Etymology_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ExtendedNote",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtendedNote", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExtendedNote_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ExtendedNoteExample",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ObjectId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtendedNoteExample", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExtendedNoteExample_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "GrammaticalInfo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GrammaticalInfo", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GrammaticalInfo_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ItemList",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemList", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemList_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LexicalRelation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LexicalRelation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LexicalRelation_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LinkedFile",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LinkedFile", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LinkedFile_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LinkedFileFolder",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LinkedFileFolder", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LinkedFileFolder_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ListItem",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    ObjectId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ListItem_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "NotebookParticipants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotebookParticipants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotebookParticipants_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "NotebookRecord",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NotebookRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NotebookRecord_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Pronunciation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pronunciation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Pronunciation_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PronunciationMedia",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PronunciationMedia", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PronunciationMedia_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ReversalEntry",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReversalEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReversalEntry_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ReversalIndex",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ClassName = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerId = table.Column<Guid>(type: "TEXT", nullable: true),
                    OwnerField = table.Column<string>(type: "TEXT", nullable: true),
                    OwnerKind = table.Column<string>(type: "TEXT", nullable: false),
                    OwnerOrder = table.Column<double>(type: "REAL", nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReversalIndex", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReversalIndex_Snapshots_SnapshotId",
                        column: x => x.SnapshotId,
                        principalTable: "Snapshots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Allomorph_OwnerId",
                table: "Allomorph",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Allomorph_SnapshotId",
                table: "Allomorph",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EntryReference_OwnerId",
                table: "EntryReference",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_EntryReference_SnapshotId",
                table: "EntryReference",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Etymology_OwnerId",
                table: "Etymology",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Etymology_SnapshotId",
                table: "Etymology",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedNote_OwnerId",
                table: "ExtendedNote",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedNote_SnapshotId",
                table: "ExtendedNote",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedNoteExample_ObjectId",
                table: "ExtendedNoteExample",
                column: "ObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedNoteExample_OwnerId",
                table: "ExtendedNoteExample",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtendedNoteExample_SnapshotId",
                table: "ExtendedNoteExample",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GrammaticalInfo_OwnerId",
                table: "GrammaticalInfo",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_GrammaticalInfo_SnapshotId",
                table: "GrammaticalInfo",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ItemList_OwnerId",
                table: "ItemList",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemList_SnapshotId",
                table: "ItemList",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LexicalRelation_OwnerId",
                table: "LexicalRelation",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_LexicalRelation_SnapshotId",
                table: "LexicalRelation",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LinkedFile_OwnerId",
                table: "LinkedFile",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_LinkedFile_SnapshotId",
                table: "LinkedFile",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LinkedFileFolder_OwnerId",
                table: "LinkedFileFolder",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_LinkedFileFolder_SnapshotId",
                table: "LinkedFileFolder",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ListItem_ObjectId",
                table: "ListItem",
                column: "ObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ListItem_OwnerId",
                table: "ListItem",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_ListItem_SnapshotId",
                table: "ListItem",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotebookParticipants_OwnerId",
                table: "NotebookParticipants",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_NotebookParticipants_SnapshotId",
                table: "NotebookParticipants",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NotebookRecord_OwnerId",
                table: "NotebookRecord",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_NotebookRecord_SnapshotId",
                table: "NotebookRecord",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pronunciation_OwnerId",
                table: "Pronunciation",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Pronunciation_SnapshotId",
                table: "Pronunciation",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PronunciationMedia_OwnerId",
                table: "PronunciationMedia",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_PronunciationMedia_SnapshotId",
                table: "PronunciationMedia",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReversalEntry_OwnerId",
                table: "ReversalEntry",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_ReversalEntry_SnapshotId",
                table: "ReversalEntry",
                column: "SnapshotId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReversalIndex_OwnerId",
                table: "ReversalIndex",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_ReversalIndex_SnapshotId",
                table: "ReversalIndex",
                column: "SnapshotId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Allomorph");

            migrationBuilder.DropTable(
                name: "EntryReference");

            migrationBuilder.DropTable(
                name: "Etymology");

            migrationBuilder.DropTable(
                name: "ExtendedNote");

            migrationBuilder.DropTable(
                name: "ExtendedNoteExample");

            migrationBuilder.DropTable(
                name: "GrammaticalInfo");

            migrationBuilder.DropTable(
                name: "ItemList");

            migrationBuilder.DropTable(
                name: "LexicalRelation");

            migrationBuilder.DropTable(
                name: "LinkedFile");

            migrationBuilder.DropTable(
                name: "LinkedFileFolder");

            migrationBuilder.DropTable(
                name: "ListItem");

            migrationBuilder.DropTable(
                name: "NotebookParticipants");

            migrationBuilder.DropTable(
                name: "NotebookRecord");

            migrationBuilder.DropTable(
                name: "Pronunciation");

            migrationBuilder.DropTable(
                name: "PronunciationMedia");

            migrationBuilder.DropTable(
                name: "ReversalEntry");

            migrationBuilder.DropTable(
                name: "ReversalIndex");

            migrationBuilder.DropColumn(
                name: "Details",
                table: "Sense");

            migrationBuilder.DropColumn(
                name: "Details",
                table: "ExampleSentence");

            migrationBuilder.DropColumn(
                name: "Details",
                table: "Entry");
        }
    }
}
