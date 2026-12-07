using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LcmCrdt.Migrations
{
    // PROTOTYPE (hand-written, no Designer file): FTS5 tables can't ALTER ADD COLUMN, so the table is dropped
    // and recreated empty. EntrySearchService.RegenerateIfMissing refills it the next time the project is opened.
    [DbContext(typeof(LcmCrdtDbContext))]
    [Migration("20261205000000_PrototypeAddExamplesToEntrySearchTable")]
    public partial class PrototypeAddExamplesToEntrySearchTable : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP TABLE EntrySearchRecord;
                CREATE VIRTUAL TABLE EntrySearchRecord USING fts5(Headword, LexemeForm, CitationForm, Definition, Gloss, Example, Translation, Id UNINDEXED, tokenize=""trigram remove_diacritics 1"");
                INSERT INTO EntrySearchRecord(EntrySearchRecord, rank) VALUES('rank', 'bm25(5, 3, 4, 1, 2, 0.5, 0.5)');
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP TABLE EntrySearchRecord;
                CREATE VIRTUAL TABLE EntrySearchRecord USING fts5(Headword, LexemeForm, CitationForm, Definition, Gloss, Id UNINDEXED, tokenize=""trigram remove_diacritics 1"");
                INSERT INTO EntrySearchRecord(EntrySearchRecord, rank) VALUES('rank', 'bm25(5, 3, 4, 1, 2)');
            ");
        }
    }
}
