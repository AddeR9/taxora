# Bank source icons

Shared, local, typographic badges for 19 common bank identities plus generic bank fallback. These are Taxora presentation badges, not official brand assets or a declaration of bank integration support. Official marks can replace the badge artwork after source/usage review. No external image service or account details are used for identification.

Only the approved skandia-v1 workbook format is mapped to a bank source in the API. CSV and unknown formats remain neutral. Source derives from the tenant-owned import batch, never the merchant, filename or guessed label. The source does not establish payment status. Match arrows are green only for the existing server-linked state; suggested/stale states use amber.

Components: BankSourceIcon, BankMatchIcon, TaxoraIcon. Reuse these in future document-level bank evidence read models. No migration or financial logic changes.

Official artwork references for later review: https://www.swedbank.com/sv/newsroom/logotype.html ; https://sebgroup.com/sv/press/pressfoton/logotyp ; https://www.handelsbanken.com/sv/press-och-nyheter/mediabank/ladda-ner-logotyp .

## Original artwork inventory (2026-12-12)

Original bank website favicon/app icon files are staged under `src/shared/assets/banks/`. `manifest.json` tracks the exact source URLs and review status. These assets are not imported into the application bundle yet. They are website icons rather than necessarily approved standalone brand marks; use rights and visual suitability require review. ICO sources were converted to PNG; no artwork was redrawn. In particular Swedbank asks for approval before its logo is used: https://www.swedbank.com/sv/newsroom/logotype.html. Continue to show local Taxora badges until the applicable artwork is cleared for use. No network request is made by the product.

Revolut and Swedbank's standalone symbol were additionally obtained from their official brand ZIP packages. The PNG copies are proportionally reduced to at most 128 px, not cropped or recolored; see source and archive member in manifest. Revolut brand guidelines: https://developer.revolut.com/docs/resources/open-banking-logo-guidelines. The SVG originals did not pass the inventory's strict static SVG checks and are not included. The catalog now covers all 19 bank identities with 20 image files (including two Swedbank alternatives). These are review assets only; no customer-facing brand usage is enabled by this change.

## Activation (2026-12-12)

The project owner reports that all 19 banks have granted permission for use. Original correspondence was not independently inspected. `BankSourceIcon` now bundles the 19 selected website/app icons; the additional Swedbank collaboration symbol remains an inactive alternative. Artwork uses proportional object-fit without cropping or recoloring; generic/typographic fallback remains available. The approved parser mapping is unchanged. Earlier inventory notes above describe the pre-activation state.
