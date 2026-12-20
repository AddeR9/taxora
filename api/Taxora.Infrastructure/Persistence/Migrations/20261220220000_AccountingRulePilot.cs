using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Taxora.Api.Data;

namespace Taxora.Api.Migrations;

[DbContext(typeof(TaxoraDb))]
[Migration("20261220220000_AccountingRulePilot")]
public sealed class AccountingRulePilot : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE "AccountRuleDrafts" (
            "Id" uuid PRIMARY KEY, "Org" uuid REFERENCES "Organizations"("Id"),
            "TypeKey" text NOT NULL, "Name" text NOT NULL,
            "Version" integer NOT NULL CHECK ("Version">0),
            "Support" jsonb NOT NULL, "Fingerprint" text NOT NULL,
            "By" uuid NOT NULL REFERENCES "Users"("Id"), "At" timestamptz NOT NULL DEFAULT now(),
            CHECK ("Org" IS NOT NULL OR "TypeKey" LIKE 'builtin:%'),
            UNIQUE NULLS NOT DISTINCT ("Org","TypeKey","Version"),
            UNIQUE NULLS NOT DISTINCT ("Org","TypeKey","Fingerprint")
        );
        CREATE TABLE "AccountRuleDecisions" (
            "Id" uuid PRIMARY KEY REFERENCES "AccountRuleDrafts"("Id"),
            "Approved" boolean NOT NULL, "Account" text, "Start" date, "End" date,
            "Source" text NOT NULL CHECK (length(trim("Source"))>0), "Url" text,
            "By" uuid NOT NULL REFERENCES "Users"("Id"), "At" timestamptz NOT NULL DEFAULT now(),
            CHECK (NOT "Approved" OR ("Account" IS NOT NULL AND "Start" IS NOT NULL AND
                "End" IS NOT NULL AND "Start"<"End" AND "Url" IS NOT NULL))
        );
        CREATE TABLE "AccountRuleRevocations" (
            "Id" uuid PRIMARY KEY REFERENCES "AccountRuleDecisions"("Id"),
            "By" uuid NOT NULL REFERENCES "Users"("Id"), "At" timestamptz NOT NULL DEFAULT now(),
            "Reason" text NOT NULL CHECK (length(trim("Reason"))>0)
        );
        CREATE TABLE "AccountRuleConsent" (
            "Id" uuid PRIMARY KEY, "Seq" bigint GENERATED ALWAYS AS IDENTITY UNIQUE,
            "Org" uuid NOT NULL REFERENCES "Organizations"("Id"), "Enabled" boolean NOT NULL,
            "By" uuid NOT NULL REFERENCES "Users"("Id"), "At" timestamptz NOT NULL DEFAULT now()
        );
        CREATE INDEX ON "AccountRuleConsent" ("Org","Seq" DESC);
        CREATE VIEW "ActiveAccountRules" AS
            SELECT d."Id",d."Org",d."TypeKey",a."Account",a."Start",a."End",a."Source",a."Url"
            FROM "AccountRuleDrafts" d JOIN "AccountRuleDecisions" a USING ("Id")
            WHERE a."Approved" AND NOT EXISTS (SELECT FROM "AccountRuleRevocations" r WHERE r."Id"=d."Id");
        CREATE FUNCTION taxora_rule_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN RAISE EXCEPTION 'Immutable account rule history' USING ERRCODE='23514'; END $$;
        DO $$ DECLARE t text;
        BEGIN
            FOREACH t IN ARRAY ARRAY['AccountRuleDrafts','AccountRuleDecisions','AccountRuleRevocations','AccountRuleConsent']
            LOOP
                EXECUTE format('CREATE TRIGGER immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON %I
                    FOR EACH STATEMENT EXECUTE FUNCTION taxora_rule_immutable()',t);
            END LOOP;
        END $$;
        ALTER TABLE "AutoPostingShadow"
            ADD COLUMN "AccountSource" text,
            ADD COLUMN "AccountRuleRevisionId" uuid REFERENCES "AccountRuleDecisions"("Id"),
            ADD COLUMN "AccountConsentId" uuid REFERENCES "AccountRuleConsent"("Id"),
            ADD CONSTRAINT "CK_ShadowAccountSource" CHECK (
                ("AccountSource" IS NULL AND "AccountRuleRevisionId" IS NULL AND "AccountConsentId" IS NULL)
                OR ("AccountSource" IS NOT NULL AND "ExpenseAccount" IS NOT NULL AND (
                  ("AccountSource"='hint' AND "AccountRuleRevisionId" IS NULL AND "AccountConsentId" IS NULL)
                  OR ("AccountSource"='rule' AND "AccountRuleRevisionId" IS NOT NULL))));
        """);

    protected override void Down(MigrationBuilder m) =>
        throw new NotSupportedException("Preserve rule and measurement history.");
}
