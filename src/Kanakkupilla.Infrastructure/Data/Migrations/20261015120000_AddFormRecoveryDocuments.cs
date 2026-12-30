using Kanakkupilla.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kanakkupilla.Infrastructure.Data.Migrations;

[DbContext(typeof(KanakkupillaDbContext))]
[Migration("20261015120000_AddFormRecoveryDocuments")]
// These technical tables are SQL-owned, deliberately outside the EF entity model.
// Inherit the preceding migration's unchanged BuildTargetModel, not an empty target.
public sealed class AddFormRecoveryDocuments : EnforceImmutableGoalCreationEvidence
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        const string slot = "((Kind IN ('Account','Budget','Goal','Transaction','Fx','Gateway') AND Context = '') OR " +
            "(Kind = 'Finance' AND Context IN ('income','emis','subscriptions','recurring-expenses','recurring-investments','recurring-savings','account-funding')))";
        migrationBuilder.Sql($"""
            CREATE TABLE RecoveryDocumentIdentities (
                Kind TEXT NOT NULL,
                Context TEXT NOT NULL,
                RecordIdentity TEXT NOT NULL CHECK(length(RecordIdentity) = 32 AND RecordIdentity NOT GLOB '*[^0-9a-f]*'),
                PRIMARY KEY (Kind,Context,RecordIdentity),
                CHECK {slot}
            );
            CREATE TABLE RecoveryDocuments (
                Kind TEXT NOT NULL,
                Context TEXT NOT NULL,
                FormatVersion INTEGER NOT NULL CHECK(typeof(FormatVersion) = 'integer' AND FormatVersion > 0),
                RecordIdentity TEXT NOT NULL,
                Revision INTEGER NOT NULL CHECK(typeof(Revision) = 'integer' AND Revision > 0),
                State INTEGER NOT NULL CHECK(State IN (1,2)),
                Payload BLOB NULL,
                PRIMARY KEY (Kind,Context),
                FOREIGN KEY (Kind,Context,RecordIdentity) REFERENCES RecoveryDocumentIdentities(Kind,Context,RecordIdentity),
                CHECK {slot},
                CHECK ((State = 1 AND typeof(Payload) = 'blob' AND length(Payload) BETWEEN 1 AND 8388608) OR (State = 2 AND Payload IS NULL))
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE RecoveryDocuments; DROP TABLE RecoveryDocumentIdentities;");
    }
}
