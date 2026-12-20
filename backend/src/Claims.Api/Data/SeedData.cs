using Claims.Domain;
using Microsoft.AspNetCore.Identity;

namespace Claims.Api.Data;

/// <summary>Demo users, policies and claims in various states so the app has something to show.</summary>
public static class SeedData
{
    public const string DemoPassword = "Passw0rd!";

    public static async Task EnsureSeededAsync(ClaimsDbContext db, TimeProvider clock)
    {
        if (db.Users.Any()) return;   // already seeded - don't duplicate on every start

        // ---------- Users (passwords stored as hashes, never plain text)
        var hasher = new PasswordHasher<AppUser>();
        AppUser U(string email, string name, UserRole role, string? market, decimal limit)
        {
            var u = new AppUser { Email = email, DisplayName = name, Role = role, Market = market, AuthorityLimit = limit };
            u.PasswordHash = hasher.HashPassword(u, DemoPassword);
            return u;
        }

        var aisyah  = U("aisyah@demo.com",  "Aisyah Rahman",   UserRole.Claimant, null, 0);
        var weiming = U("weiming@demo.com", "Tan Wei Ming",    UserRole.Claimant, null, 0);
        var somchai = U("somchai@demo.com", "Somchai Prasert", UserRole.Claimant, null, 0);
        var raj     = U("raj@demo.com",     "Raj Kumar",       UserRole.Handler,  "MY", 20_000);
        var meiling = U("meiling@demo.com", "Lim Mei Ling",    UserRole.Handler,  "MY", 20_000);
        var jason   = U("jason@demo.com",   "Jason Ng",        UserRole.Handler,  "SG", 15_000);
        var manager = U("manager@demo.com", "Priya Nair (Regional Manager)", UserRole.Manager, null, 1_000_000);
        db.Users.AddRange(aisyah, weiming, somchai, raj, meiling, jason, manager);

        // ---------- Policies (active from 6 months ago to 6 months ahead)
        var now = clock.GetUtcNow().UtcDateTime;
        Policy P(string no, AppUser holder, ClaimType t, string mkt, decimal si, decimal excess, string item) => new()
        {
            PolicyNumber = no, HolderUserId = holder.Id, ProductType = t, Market = mkt,
            Currency = Markets.CurrencyByMarket[mkt], SumInsured = si, Excess = excess, InsuredItem = item,
            StartDate = now.AddMonths(-6).Date, EndDate = now.AddMonths(6).Date,
        };
        var pAisyahMotor  = P("MY-MOT-100231", aisyah,  ClaimType.Motor,    "MY", 60_000,  500,   "Perodua Myvi - WXY 1234");
        var pAisyahHome   = P("MY-PRP-200877", aisyah,  ClaimType.Property, "MY", 350_000, 1_000, "12 Jalan Kota, Klang");
        var pWeiMotor     = P("SG-MOT-300412", weiming, ClaimType.Motor,    "SG", 80_000,  800,   "Toyota Corolla - SKA 8821 Z");
        var pSomchaiMotor = P("TH-MOT-400019", somchai, ClaimType.Motor,    "TH", 800_000, 5_000, "Honda City - 1กข 2345");
        db.Policies.AddRange(pAisyahMotor, pAisyahHome, pWeiMotor, pSomchaiMotor);

        DateTime D(double daysAgo) => now.AddDays(-daysAgo);

        // ---------- Claims - one per interesting situation, built THROUGH the domain rules
        // 1. Unassigned for 5 days -> shows as an SLA breach
        var c1 = Claim.Submit(pAisyahMotor, aisyah, ClaimType.Motor, D(6), "Persiaran Sultan Ibrahim, Klang",
            "Rear-ended at traffic light. Rear bumper and boot damaged.", 4_800, D(5));

        // 2. Waiting on the claimant
        var c2 = Claim.Submit(pAisyahHome, aisyah, ClaimType.Property, D(14), "12 Jalan Kota, Klang",
            "Burst pipe in upstairs bathroom, water damage to ceiling and living room.", 18_000, D(12));
        c2.Assign(raj, raj, D(11));
        c2.SetReserve(raj, 15_000, "Initial assessment from photos", D(11));
        c2.RequestInformation(raj, "Please provide the plumber's report and photos of the damaged ceiling.", D(10));

        // 3. In review, Singapore
        var c3 = Claim.Submit(pWeiMotor, weiming, ClaimType.Motor, D(4), "PIE towards Changi",
            "Side-swiped by lorry changing lanes. Driver-side doors damaged.", 9_200, D(3));
        c3.Assign(jason, jason, D(2));
        c3.SetReserve(jason, 7_500, "Workshop quotation received", D(1));

        // 4. Fully settled
        var c4 = Claim.Submit(pAisyahMotor, aisyah, ClaimType.Motor, D(45), "Federal Highway",
            "Windscreen cracked by flying debris.", 3_500, D(40));
        c4.Assign(raj, raj, D(39));
        c4.Approve(raj, 3_200, "Windscreen replacement at panel workshop", D(35));
        c4.Settle(raj, "PAY-MY-778812", D(30));

        // 5. Rejected
        var c5 = Claim.Submit(pWeiMotor, weiming, ClaimType.Motor, D(22), "Bukit Timah Road",
            "Hit a kerb while parking, front wheel and suspension damaged.", 6_000, D(20));
        c5.Assign(jason, jason, D(19));
        c5.Reject(jason, "Driver at time of incident is an excluded driver under the policy.", D(15));

        // 6. New, Thailand - no TH handler exists, so only the manager can pick it up
        var c6 = Claim.Submit(pSomchaiMotor, somchai, ClaimType.Motor, D(2), "Sukhumvit Rd, Bangkok",
            "Collision at junction, front-end damage.", 45_000, D(1));

        // 7. Approved but not yet paid - still counts as exposure
        var c7 = Claim.Submit(pAisyahHome, aisyah, ClaimType.Property, D(9), "12 Jalan Kota, Klang",
            "Break-in, TV and laptop stolen. Police report lodged.", 12_500, D(8));
        c7.Assign(meiling, meiling, D(7));
        c7.Approve(meiling, 12_000, "Police report and receipts verified", D(2));

        db.Claims.AddRange(c1, c2, c3, c4, c5, c6, c7);
        await db.SaveChangesAsync();

        // Seeded history shouldn't trigger notifications on first start - mark it as already published.
        var seededAt = clock.GetUtcNow().UtcDateTime;
        foreach (var m in db.Outbox) m.PublishedAt = seededAt;
        await db.SaveChangesAsync();
    }
}