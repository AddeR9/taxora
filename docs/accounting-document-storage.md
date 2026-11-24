# Accounting document storage — first backend slice (draft)
 
Design: Railway private S3-compatible bucket in Amsterdam (ams), separate staging/production buckets and credentials; PostgreSQL metadata. Do not use the Åkarnet SourceDocument/SyncRun tables for customer uploads. Store immutable originals under organization/id keys, not filenames. No public object links. Never expose credentials or raw keys in DTOs. Existing UI remains local preview until API integration is done.

## Configuration (server only)
AccountingStorage__Endpoint (HTTPS), AccountingStorage__Bucket, AccountingStorage__Region (S3 signing region from bucket credentials), AccountingStorage__AccessKeyId, AccountingStorage__SecretAccessKey. Set using environment-scoped secret references. Without config the upload/download endpoints return 503. No bucket is created by this PR. No database migration at application startup; back up the staging DB then use the existing explicit --migrate-only flow. Never apply pending unrelated Railway changes.

## API
GET /api/accounting-documents lists up to 500 active records (pagination required before production). POST same path, multipart/form-data, one file, 25 MB limit, existing CSRF token; frontend should queue multiple uploads individually. GET /{id}/original streams an attachment through the authenticated server. DELETE /{id} excludes an unreviewed record, keeps original and records user/time. Owner/admin membership must resolve to exactly one organization. All queries scoped to that organization, no agency access yet. Duplicate exact bytes blocked per organization, including excluded files (restore workflow to follow). PDF/JPEG/PNG/WebP signatures checked, not malware scanning; HEIC/Excel support and quarantine/scan required before real data. No month inferred from upload time: all records need review.

## Remaining before staging activation
- Compile/build, EF pending-model check and migration on disposable DB; snapshot manually updated and must be verified.
- Integration tests for authorization across organizations, CSRF, size/type rejection, dedup race, storage failures, immutable originals and exclusion; S3 compatibility smoke test.
- Confirm Railway signing configuration, private bucket and region. Configure secrets and quotas, logging without document data, pagination and orphan reconciliation. Upload before DB commit may leave orphan objects; never auto-delete when commit outcome is unclear.
- Integrate approved React UI with real API, support list/update/period selection and reload, preserve monthly accordion and report status. Add preview (safe rendering), audit trail, restore/correction and document retention policy.
- Agency access only through approved active links, same data source. No AI, SIE export or accounting rules yet.

## Follow-up
Staging bucket provisioned in Amsterdam with Railway secret references (no copied credentials); signing region reported as auto, virtual-host addressing. React now calls the API and supports manual month/type updates. Original download is attachment-only until safe preview is implemented. CI and real end-to-end checks still required; no migration or deployment yet. Pagination uses 200 records per page; concurrent list changes may shift page boundaries, revisit cursor pagination before production.
