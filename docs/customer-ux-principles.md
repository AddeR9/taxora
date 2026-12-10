# Customer UX and cash accounting

- Automation first: suggest categories from available information without redundant questions.
- Trust by default: bank import is optional. A user-supplied payment statement is a possible source of evidence; uploading an unpaid invoice alone does not establish payment or payment date.
- Human override: allow correction, exclusion, and undo for drafts, preserve original documents and manual choices, and use traceable corrections for booked entries.
- Exception-driven UX: ask only when required information is absent; prefer concise grouped confirmation over repetitive dialogs.
- Progressive disclosure: short labels, meaningful icons, details on demand, accessible actions and mobile layouts.
- Keep accounting rules in the domain, not in presentation or AI.

The initial icon implementation is dependency-free, maps existing server categories to a shared visual vocabulary, and preserves current permissions and accounting behavior. Unknown and ambiguous categories use a generic document icon. Subsequent work should cover manual payment evidence and document-level override; this is not yet a complete implementation of these principles.

Positive confirmation actions use the shared green `taxora-doc-confirm` variant (including future payment confirmation). Ordinary save/upload actions stay navy; destructive confirmations stay red. Keep visible action labels, disabled states and keyboard focus; never communicate meaning through color alone.
