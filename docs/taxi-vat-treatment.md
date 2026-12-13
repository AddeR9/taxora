# Taxi VAT treatment — first policy boundary

Rule: `taxi-vat-v1`. Source review: 2026-12-13.

Authoritative references:
- [Skatteverket — Bilar och moms](https://www.skatteverket.se/foretagorganisationer/moms/sarskildareglerforvissavarortjanster/bilarmoms.4.58d555751259e4d6616800010628.html)
- [Skatteverket — Köpa varor eller tjänster till företaget](https://www.skatteverket.se/foretag/moms/kopavarorochtjanster/inkoptillforetaget.4.7459477810df5bccdd480005156.html)
- [Skatteverket — Momssatser och undantag från moms](https://www.skatteverket.se/foretag/moms/momssatser.4.58d555751259e4d66168000409.html)

The domain policy evaluates established facts for ordinary domestic costs, qualifying vehicle operating costs and taxable taxi rental, and pure insurance premiums or vehicle tax. It never manufactures VAT from gross amount, distinguishes missing VAT from documented zero, and does not apply the general passenger-car rental 50% rule to qualifying taxi rentals. Purchase, financial lease, foreign VAT, reverse charge, partial entitlement and adjustments remain outside the automatic pilot. For privately held vehicles, the narrower deduction rule is not automatically implemented.

Account hints only route the assessment. Neither AI-extracted VAT nor an owner-attested VAT-registered profile proves the legal entitlement for a purchase. The readiness reader supplies no verified tax facts yet. A future adapter must bind source validity, actual purchase nature, tax entitlement, use and vehicle status to the appropriate document revision and applicable period; any future writer must revalidate them. The assessment does not establish income-tax deductibility, authorize posting, handle output VAT/private use or modify the existing journal writer. Zero deduction does not authorize an expense.

Do not expose a series of per-document verification checkboxes to satisfy the internal facts. Reuse existing reliable evidence, and surface only unresolved exceptions.
