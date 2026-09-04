using Marketwatch.Core.Domain;
using Marketwatch.Core.Primitives;
using Marketwatch.Data.Entities;

namespace Marketwatch.Data.Seeding;

/// <summary>
/// Starting values for the fee and shipping models.
/// <para>
/// These are plausible defaults, not verified tariffs: marketplaces change their fee schedules several
/// times a year, and the exact rate depends on category, seller status and contract. Every profile is
/// editable, and the seeder never touches a row the user has changed. Anything that matters for real
/// money must be checked against the current price list before trusting a margin.
/// </para>
/// </summary>
internal static class DefaultFeeProfiles
{
    public static IReadOnlyList<FeeProfile> Create(DateTimeOffset now) =>
    [
        new FeeProfile
        {
            Marketplace = Marketplaces.Ebay,
            Name = "eBay gewerblich (Standard)",
            Currency = Currency.Eur,
            CommissionBasisPoints = 1100,
            FixedFeeCents = 35,
            PaymentBasisPoints = 0,
            PaymentFixedCents = 0,
            PackagingCents = 60,
            ReturnRateBasisPoints = 300,
            TaxationMode = TaxationMode.MarginScheme,
            VatBasisPoints = 1900,
            DefaultShippingCarrier = "DHL",
            IsDefault = true,
            UpdatedAt = now,
            Notes = "Schätzwert: Verkaufsprovision inkl. Zahlungsabwicklung, kategorieabhängig. Bitte prüfen.",
        },
        new FeeProfile
        {
            Marketplace = Marketplaces.Ebay,
            Name = "eBay privat",
            Currency = Currency.Eur,
            CommissionBasisPoints = 0,
            FixedFeeCents = 0,
            PackagingCents = 60,
            ReturnRateBasisPoints = 100,
            TaxationMode = TaxationMode.SmallBusiness,
            VatBasisPoints = 0,
            DefaultShippingCarrier = "DHL",
            UpdatedAt = now,
            Notes = "Privatverkauf ohne Verkaufsprovision. Schätzwert, bitte prüfen.",
        },
        new FeeProfile
        {
            Marketplace = Marketplaces.EbayKleinanzeigen,
            Name = "Kleinanzeigen (Abholung)",
            Currency = Currency.Eur,
            CommissionBasisPoints = 0,
            PackagingCents = 0,
            ReturnRateBasisPoints = 0,
            TaxationMode = TaxationMode.MarginScheme,
            VatBasisPoints = 1900,
            IsDefault = true,
            UpdatedAt = now,
            Notes = "Abholung ohne Gebühren. Für \"Direkt kaufen\" ein eigenes Profil mit Provision anlegen.",
        },
        new FeeProfile
        {
            Marketplace = Marketplaces.Vinted,
            Name = "Vinted (Verkäufer)",
            Currency = Currency.Eur,
            CommissionBasisPoints = 0,
            PackagingCents = 40,
            ReturnRateBasisPoints = 200,
            TaxationMode = TaxationMode.MarginScheme,
            VatBasisPoints = 1900,
            IsDefault = true,
            UpdatedAt = now,
            Notes = "Der Käuferschutz wird vom Käufer getragen und erhöht dessen Effektivpreis, nicht die Verkäuferkosten.",
        },
        new FeeProfile
        {
            Marketplace = Marketplaces.Hood,
            Name = "Hood.de (Standard)",
            Currency = Currency.Eur,
            CommissionBasisPoints = 700,
            FixedFeeCents = 0,
            PackagingCents = 60,
            ReturnRateBasisPoints = 200,
            TaxationMode = TaxationMode.MarginScheme,
            VatBasisPoints = 1900,
            DefaultShippingCarrier = "Hermes",
            IsDefault = true,
            UpdatedAt = now,
            Notes = "Schätzwert, hängt vom gewählten Verkäuferpaket ab. Bitte prüfen.",
        },
        new FeeProfile
        {
            Marketplace = Marketplaces.Amazon,
            Name = "Amazon (Kategorie Standard)",
            Currency = Currency.Eur,
            CommissionBasisPoints = 1500,
            FixedFeeCents = 0,
            PackagingCents = 60,
            ReturnRateBasisPoints = 500,
            TaxationMode = TaxationMode.Standard,
            VatBasisPoints = 1900,
            DefaultShippingCarrier = "DHL",
            IsDefault = true,
            CategoryCommissionOverrides = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["books"] = 1500,
                ["electronics"] = 700,
                ["videogames"] = 1500,
            },
            UpdatedAt = now,
            Notes = "Schätzwert je Kategorie, ohne FBA- und Lagergebühren. Bitte prüfen.",
        },
    ];

    public static IReadOnlyList<ShippingTariff> CreateShippingTariffs(DateTimeOffset now) =>
    [
        Tariff("DHL", "Päckchen S", 2000, 399, now, 35, 25, 10),
        Tariff("DHL", "Päckchen M", 2000, 479, now, 60, 30, 15),
        Tariff("DHL", "Paket 2 kg", 2000, 549, now, 60, 30, 15),
        Tariff("DHL", "Paket 5 kg", 5000, 699, now, 120, 60, 60),
        Tariff("DHL", "Paket 10 kg", 10000, 1049, now, 120, 60, 60),
        Tariff("DHL", "Paket 31,5 kg", 31500, 1649, now, 120, 60, 60),
        Tariff("Hermes", "Päckchen S", 1000, 450, now, 25, 17, 10),
        Tariff("Hermes", "Paket M", 5000, 520, now, 50, 30, 20),
        Tariff("Hermes", "Paket L", 10000, 650, now, 75, 40, 35),
        Tariff("Hermes", "Paket XL", 25000, 1250, now, 120, 60, 60),
        Tariff("DPD", "Paket S", 3000, 549, now, 60, 30, 20),
        Tariff("DPD", "Paket M", 10000, 749, now, 100, 50, 40),
        Tariff("DPD", "Paket L", 20000, 999, now, 175, 60, 60),
    ];

    private static ShippingTariff Tariff(
        string carrier,
        string name,
        int maxWeightGrams,
        long priceCents,
        DateTimeOffset now,
        int maxLengthCm,
        int maxWidthCm,
        int maxHeightCm) =>
        new()
        {
            Carrier = carrier,
            Name = name,
            MaxWeightGrams = maxWeightGrams,
            PriceCents = priceCents,
            Currency = Currency.Eur,
            MaxLengthCm = maxLengthCm,
            MaxWidthCm = maxWidthCm,
            MaxHeightCm = maxHeightCm,
            UpdatedAt = now,
        };
}
