# Vendored GSTR-1 Offline Tool JSON Schema

`gstr1-offline.schema.json` encodes the GSTN GSTR-1 / IFF Offline Tool JSON structure (v3.2+, incorporating the May 2025 Table 12 `hsn_b2b` / `hsn_b2c` split and Notification 02/2024-CT B2CL layout) for the Phase 1 domestic sections rendered by `Gstr1JsonRenderer`:

- `gstin`, `fp`
- `b2b` (Table 4A)
- `b2cl` (Table 5A)
- `b2cs` (Table 7)
- `cdnr` (Table 9B, registered credit notes)
- `cdnur` (Table 9B, unregistered B2CL credit notes)
- `nil` (Table 8, nil-rated / exempt / non-GST)
- `hsn` (`hsn_b2b` and `hsn_b2c`, Table 12)
- `doc_issue` (Table 13, outward invoices `doc_num = 1` and credit notes `doc_num = 5`)

Reference: GSTN Returns Offline Tool v3.2 / GSTR-1 Save API schema (`https://developer.gst.gov.in/`).
When updating the rendered portal format (for example, adding exports, SEZ, debit notes, or Table 14 ECO supplies in a future phase), update this schema and the accompanying renderer tests together.
