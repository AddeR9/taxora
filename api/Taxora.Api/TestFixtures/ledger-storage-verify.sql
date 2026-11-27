-- Synthetic ledger invariant regression. No external service or real customer data.
BEGIN;
INSERT INTO "Users" ("Id","Email","NormalizedEmail","CreatedAt")
VALUES ('a1000000-0000-4000-8000-000000000001','ledger-ci@example.invalid','LEDGER-CI@EXAMPLE.INVALID',now());
INSERT INTO "Organizations" ("Id","DisplayName","LegalForm","ProfileStatus","CreatedAt") VALUES
('a2000000-0000-4000-8000-000000000001','Ledger CI','sole_proprietorship','needs_details',now()),
('a2000000-0000-4000-8000-000000000002','Other CI','sole_proprietorship','needs_details',now());
INSERT INTO "OrganizationMembers" ("Id","OrganizationId","UserId","Role","CreatedAt")
VALUES ('a3000000-0000-4000-8000-000000000001','a2000000-0000-4000-8000-000000000001','a1000000-0000-4000-8000-000000000001','owner',now());
INSERT INTO "AccountingDocuments" ("Id","OrganizationId","UploadedByUserId","FileName","ContentType","ObjectKey","Sha256","ByteLength","Kind","Status","AnalysisState","Revision","CreatedAt")
VALUES
('a4000000-0000-4000-8000-000000000001','a2000000-0000-4000-8000-000000000001','a1000000-0000-4000-8000-000000000001','synthetic.pdf','application/pdf','ci/ledger/1',repeat('A',64),100,'receipt','needs_review','manual','a5000000-0000-4000-8000-000000000001',now()),
('a4000000-0000-4000-8000-000000000002','a2000000-0000-4000-8000-000000000001','a1000000-0000-4000-8000-000000000001','synthetic2.pdf','application/pdf','ci/ledger/2',repeat('B',64),100,'receipt','needs_review','manual','a5000000-0000-4000-8000-000000000002',now());
INSERT INTO "LedgerFiscalYears" ("OrganizationId","Year","ChartVersion") VALUES
('a2000000-0000-4000-8000-000000000001',2027,'ci'),
('a2000000-0000-4000-8000-000000000002',2027,'ci');
INSERT INTO "LedgerAccounts" VALUES
('a2000000-0000-4000-8000-000000000001',2027,'5611','Fuel'),
('a2000000-0000-4000-8000-000000000001',2027,'2641','VAT'),
('a2000000-0000-4000-8000-000000000001',2027,'1930','Bank'),
('a2000000-0000-4000-8000-000000000002',2027,'6999', 'Other');

INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate","DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence")
VALUES ('a6000000-0000-4000-8000-000000000001','a2000000-0000-4000-8000-000000000001',2027,1,'2027-01-05','2027-01-04','a4000000-0000-4000-8000-000000000001','a5000000-0000-4000-8000-000000000001',repeat('A',64),'ci','a1000000-0000-4000-8000-000000000001','{"synthetic":true}');
DO $$
BEGIN
    BEGIN
        INSERT INTO "LedgerVoucherLines" VALUES ('a2000000-0000-4000-8000-000000000001',2027,'a6000000-0000-4000-8000-000000000001',1,'6999',500,0);
        RAISE EXCEPTION 'Expected cross-tenant account rejection';
    EXCEPTION WHEN foreign_key_violation THEN NULL; END;
    BEGIN
        INSERT INTO "LedgerVoucherLines" VALUES ('a2000000-0000-4000-8000-000000000001',2027,'a6000000-0000-4000-8000-000000000001',1,'5611',500.001,0);
        RAISE EXCEPTION 'Expected precision rejection';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
INSERT INTO "LedgerVoucherLines" VALUES
('a2000000-0000-4000-8000-000000000001',2027,'a6000000-0000-4000-8000-000000000001',1,'5611',400,0),
('a2000000-0000-4000-8000-000000000001',2027,'a6000000-0000-4000-8000-000000000001',2,'2641',100,0),
('a2000000-0000-4000-8000-000000000001',2027,'a6000000-0000-4000-8000-000000000001',3,'1930',0,500);
UPDATE "LedgerVouchers" SET "Sealed" = true WHERE "Number" = 1;
SET CONSTRAINTS ALL IMMEDIATE;
DO $$
BEGIN
    IF (SELECT count(*) FROM "LedgerJournal") <> 3 OR
        (SELECT sum("Debit" - "Credit") FROM "LedgerJournal") <> 0 OR
        (SELECT "MovementBalance" FROM "LedgerGeneralLedger" WHERE "Account" = '1930') IS DISTINCT FROM -500::numeric THEN
        RAISE EXCEPTION 'Unexpected journal/ledger';
    END IF;
    BEGIN
        UPDATE "LedgerVouchers" SET "Sealed" = false WHERE "Number" = 1;
        RAISE EXCEPTION 'Expected unseal rejection';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        DELETE FROM "LedgerVoucherLines" WHERE "LineNumber" = 1;
        RAISE EXCEPTION 'Expected deletion rejection';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        INSERT INTO "LedgerVoucherLines" VALUES ('a2000000-0000-4000-8000-000000000001',2027,'a6000000-0000-4000-8000-000000000001',4,'5611',10,0);
        RAISE EXCEPTION 'Expected append rejection';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        UPDATE "AccountingDocuments" SET "ExcludedAt" = now() WHERE "Id" = 'a4000000-0000-4000-8000-000000000001';
        RAISE EXCEPTION 'Expected original protection';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN
        INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate","DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence")
        VALUES ('a6000000-0000-4000-8000-000000000002','a2000000-0000-4000-8000-000000000001',2027,2,'2027-01-05','2027-01-04','a4000000-0000-4000-8000-000000000001','a5000000-0000-4000-8000-000000000001',repeat('A',64),'ci','a1000000-0000-4000-8000-000000000001','{"synthetic":true}');
        RAISE EXCEPTION 'Expected duplicate receipt rejection';
    EXCEPTION WHEN unique_violation THEN NULL; END;
END $$;
SET CONSTRAINTS ALL DEFERRED;
DO $$
BEGIN
    BEGIN
        INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate","DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence")
        VALUES ('a6000000-0000-4000-8000-000000000002','a2000000-0000-4000-8000-000000000001',2027,2,'2027-01-05','2027-01-04','a4000000-0000-4000-8000-000000000002','a5000000-0000-4000-8000-000000000002',repeat('B',64),'ci','a1000000-0000-4000-8000-000000000001','{"synthetic":true}');
        INSERT INTO "LedgerVoucherLines" VALUES ('a2000000-0000-4000-8000-000000000001',2027,'a6000000-0000-4000-8000-000000000002',1,'5611',100,0);
        UPDATE "LedgerVouchers" SET "Sealed" = true WHERE "Number" = 2;
        SET CONSTRAINTS ALL IMMEDIATE;
        RAISE EXCEPTION 'Expected unbalanced rejection';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $$;
UPDATE "LedgerFiscalYears" SET "LockedThrough" = '2027-01-31' WHERE "OrganizationId" = 'a2000000-0000-4000-8000-000000000001';
DO $$
BEGIN
    BEGIN
        INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate","DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence")
        VALUES ('a6000000-0000-4000-8000-000000000002','a2000000-0000-4000-8000-000000000001',2027,2,'2027-01-05','2027-01-04','a4000000-0000-4000-8000-000000000002','a5000000-0000-4000-8000-000000000002',repeat('B',64),'ci','a1000000-0000-4000-8000-000000000001','{"synthetic":true}');
        RAISE EXCEPTION 'Expected closed-period rejection';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $$;

-- Reverse the sealed original with exact opposite lines and separate voucher number.
SET CONSTRAINTS ALL DEFERRED;
INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate","DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence","ReversesVoucherId")
VALUES ('a6000000-0000-4000-8000-000000000003','a2000000-0000-4000-8000-000000000001',2027,2,'2027-02-01','2027-01-04','a4000000-0000-4000-8000-000000000001','a5000000-0000-4000-8000-000000000001',repeat('A',64),'reversal-v1','a1000000-0000-4000-8000-000000000001','{"reason":"synthetic correction"}','a6000000-0000-4000-8000-000000000001');
INSERT INTO "LedgerVoucherLines" ("OrganizationId","Year","VoucherId","LineNumber","Account","Debit","Credit")
SELECT "OrganizationId","Year",'a6000000-0000-4000-8000-000000000003',"LineNumber","Account","Credit","Debit"
FROM "LedgerVoucherLines" WHERE "VoucherId" = 'a6000000-0000-4000-8000-000000000001';
UPDATE "LedgerVouchers" SET "Sealed" = true WHERE "Id" = 'a6000000-0000-4000-8000-000000000003';
SET CONSTRAINTS ALL IMMEDIATE;
DO $$ BEGIN
    IF (SELECT count(*) FROM "LedgerJournal") <> 6 OR EXISTS (
        SELECT "Account" FROM "LedgerJournal" GROUP BY "Account" HAVING sum("Debit" - "Credit") <> 0) THEN
        RAISE EXCEPTION 'Expected both original and exact reversal in journal';
    END IF;
    BEGIN
        INSERT INTO "LedgerVouchers" ("Id","OrganizationId","Year","Number","PostingDate","DocumentDate","DocumentId","DocumentRevision","SourceSha256","RuleVersion","PostedByUserId","Evidence","ReversesVoucherId")
        VALUES ('a6000000-0000-4000-8000-000000000004','a2000000-0000-4000-8000-000000000001',2027,3,'2027-02-01','2027-01-04','a4000000-0000-4000-8000-000000000001','a5000000-0000-4000-8000-000000000001',repeat('A',64),'reversal-v1','a1000000-0000-4000-8000-000000000001','{"reason":"duplicate"}','a6000000-0000-4000-8000-000000000001');
        RAISE EXCEPTION 'Expected duplicate reversal rejection';
    EXCEPTION WHEN unique_violation THEN NULL; END;
END $$;
ROLLBACK;
SELECT 'Ledger invariant checks passed' AS result;
