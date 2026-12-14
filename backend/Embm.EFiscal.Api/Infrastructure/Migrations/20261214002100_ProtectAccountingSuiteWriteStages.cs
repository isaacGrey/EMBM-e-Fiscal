using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Embm.EFiscal.Api.Infrastructure.Migrations;

[DbContext(typeof(EfiscalDbContext))]
[Migration("20261214002100_ProtectAccountingSuiteWriteStages")]
public sealed class ProtectAccountingSuiteWriteStages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ProtectOperation(true));

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(ProtectOperation(false));

    private static string ProtectOperation(bool bridge)
    {
        var mutableEvidence = bridge ? "-'BridgeWriteStage'-'BridgeDraftKey'-'BridgeObservation'" : "";
        var stageGuard = bridge ? """
            IF (NEW."BridgeWriteStage" IS NOT NULL OR NEW."BridgeDraftKey" IS NOT NULL OR NEW."BridgeObservation" IS NOT NULL)
                AND (NEW."BridgeRegistrationId" IS NULL OR NEW."SubmittedAt" IS NULL OR TG_OP = 'INSERT')
            THEN RAISE EXCEPTION 'Bridge write evidence requires a pinned submitted operation'; END IF;
            IF TG_OP = 'UPDATE' AND (
                (OLD."BridgeDraftKey" IS NOT NULL AND NEW."BridgeDraftKey" IS DISTINCT FROM OLD."BridgeDraftKey") OR
                (OLD."BridgeObservation" IS NOT NULL AND NEW."BridgeObservation" IS DISTINCT FROM OLD."BridgeObservation") OR
                (NEW."BridgeWriteStage" IS DISTINCT FROM OLD."BridgeWriteStage" AND NOT COALESCE((
                    (OLD."BridgeWriteStage" IS NULL AND NEW."BridgeWriteStage" = 'Creating') OR
                    (OLD."BridgeWriteStage" = 'Creating' AND NEW."BridgeWriteStage" IN ('Draft','Posted')) OR
                    (OLD."BridgeWriteStage" = 'Draft' AND NEW."BridgeWriteStage" IN ('Posting','Posted')) OR
                    (OLD."BridgeWriteStage" = 'Posting' AND NEW."BridgeWriteStage" = 'Posted')
                ), FALSE))
            ) THEN RAISE EXCEPTION 'The bridge write stage cannot be repeated or reversed'; END IF;
            """ : "";
        return $$"""
            CREATE OR REPLACE FUNCTION connect_protect_sync_operation() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP = 'DELETE' THEN RAISE EXCEPTION 'Synchronization operation history is permanent'; END IF;
                IF TG_OP = 'INSERT' AND (NOT EXISTS (
                    SELECT 1 FROM "DocumentOutboxMessages" j WHERE j."Id" = NEW."Id" AND j."DocumentId" = NEW."DocumentId" AND j."Kind" = 'Accounting'
                ) OR NOT EXISTS (
                    SELECT 1 FROM "MappingProfiles" p JOIN "ExternalConnections" c ON p."ConnectionId" = c."Id"
                    WHERE p."Id" = NEW."ProfileId" AND c."Id" = NEW."ConnectionId" AND c."ConnectorVersionId" = NEW."ConnectorVersionId"
                )) THEN RAISE EXCEPTION 'Synchronization identity or destination does not match'; END IF;
                IF TG_OP = 'UPDATE' AND ((to_jsonb(NEW)-'SubmittedAt'-'ConfirmedAt'-'MappingNumber'{{mutableEvidence}}) IS DISTINCT FROM
                    (to_jsonb(OLD)-'SubmittedAt'-'ConfirmedAt'-'MappingNumber'{{mutableEvidence}}) OR
                    (OLD."SubmittedAt" IS NOT NULL AND (NEW."SubmittedAt",NEW."MappingNumber") IS DISTINCT FROM (OLD."SubmittedAt",OLD."MappingNumber")) OR
                    (OLD."ConfirmedAt" IS NOT NULL AND NEW."ConfirmedAt" IS DISTINCT FROM OLD."ConfirmedAt"))
                THEN RAISE EXCEPTION 'The synchronization destination and submitted mapping are immutable'; END IF;
                {{stageGuard}}
                RETURN NEW;
            END;
            $$;
            """;
    }
}
