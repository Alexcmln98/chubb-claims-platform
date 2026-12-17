# AI working journal

## Step 1 – Solution skeleton
**Asked:** How to structure a .NET solution for a claims platform.
**Accepted:** Domain / Api / Tests split; modular monolith instead of microservices; SQLite for zero-setup.
**Challenged:** AI proposed .NET 8. I checked Microsoft's support policy: .NET 8 and 9 reached end of support on 10 Nov 2026. Switched to .NET 10 LTS (supported to Nov 2028) and pinned it with global.json.
**Why:** Domain rules testable without a DB; one team + 3h build doesn't justify microservices; a new platform shouldn't start on an unsupported runtime.
**Security:** Build flagged NU1903 – transitive dependency Microsoft.Bcl.Cryptography 10.0.2 has a high-severity CVE.
Pinned a patched version directly. Treat NuGet Audit warnings as must-fix (insurance = regulated data).