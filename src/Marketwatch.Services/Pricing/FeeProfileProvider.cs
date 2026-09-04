using Marketwatch.Core.Domain;
using Marketwatch.Core.Pricing;
using Marketwatch.Data;
using Marketwatch.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Marketwatch.Services.Pricing;

/// <summary>
/// Supplies the fee model and the shipping estimate a margin calculation needs.
/// <para>
/// The seeded values are defaults, not verified tariffs. Everything here is editable, and a profile the
/// user corrected is the one that is used — a margin computed on a guessed commission is worth nothing.
/// </para>
/// </summary>
public sealed class FeeProfileProvider(
    IDbContextFactory<MarketwatchDbContext> contextFactory,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Weight assumed when the listing says nothing about it. Deliberately on the heavier side: a
    /// shipping estimate that is too low turns a loss into an apparent profit.
    /// </summary>
    public const int DefaultAssumedWeightGrams = 1000;

    public async Task<FeeProfileSnapshot> GetAsync(
        string marketplace,
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        FeeProfile? profile = await context.FeeProfiles
            .AsNoTracking()
            .Where(candidate => candidate.Marketplace == marketplace)
            .OrderByDescending(candidate => candidate.IsUserModified)
            .ThenByDescending(candidate => candidate.IsDefault)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (profile is null)
        {
            // No profile at all: assume no fees rather than inventing some, and let the missing profile
            // show up in the UI instead of hiding inside a number.
            return new FeeProfileSnapshot
            {
                Marketplace = marketplace,
                Name = "Kein Gebührenprofil hinterlegt",
            };
        }

        decimal commission = profile.CommissionPercent;

        if (category is not null
            && profile.CategoryCommissionOverrides.TryGetValue(category, out int overrideBasisPoints))
        {
            commission = overrideBasisPoints / 100m;
        }

        return new FeeProfileSnapshot
        {
            Marketplace = profile.Marketplace,
            Name = profile.Name,
            Currency = profile.Currency,
            CommissionPercent = commission,
            CommissionCapCents = profile.CommissionCapCents,
            FixedFeeCents = profile.FixedFeeCents,
            PaymentPercent = profile.PaymentPercent,
            PaymentFixedCents = profile.PaymentFixedCents,
            PackagingCents = profile.PackagingCents,
            ReturnRatePercent = profile.ReturnRatePercent,
            TaxationMode = profile.TaxationMode,
            VatPercent = profile.VatPercent,
        };
    }

    /// <summary>
    /// Cheapest tariff of the marketplace's default carrier that carries the assumed weight. Returns
    /// null when no tariff fits, so the caller can say "unknown" instead of assuming free shipping.
    /// </summary>
    public async Task<long?> EstimateShippingCentsAsync(
        string marketplace,
        int weightGrams = DefaultAssumedWeightGrams,
        CancellationToken cancellationToken = default)
    {
        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        string? carrier = await context.FeeProfiles
            .AsNoTracking()
            .Where(profile => profile.Marketplace == marketplace && profile.DefaultShippingCarrier != null)
            .Select(profile => profile.DefaultShippingCarrier)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        IQueryable<ShippingTariff> tariffs = context.ShippingTariffs
            .AsNoTracking()
            .Where(tariff => tariff.MaxWeightGrams >= weightGrams);

        if (carrier is not null)
        {
            tariffs = tariffs.Where(tariff => tariff.Carrier == carrier);
        }

        return await tariffs
            .OrderBy(tariff => tariff.PriceCents)
            .Select(tariff => (long?)tariff.PriceCents)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Marks a profile as user-modified so seeding never touches it again.</summary>
    public async Task SaveAsync(FeeProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);

        await using MarketwatchDbContext context =
            await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

        profile.IsUserModified = true;
        profile.UpdatedAt = timeProvider.GetUtcNow();

        context.FeeProfiles.Update(profile);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
