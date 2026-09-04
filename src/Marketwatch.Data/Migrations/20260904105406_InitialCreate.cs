using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Marketwatch.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fee_profiles",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Marketplace = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    CommissionBasisPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    CommissionCapCents = table.Column<long>(type: "INTEGER", nullable: true),
                    FixedFeeCents = table.Column<long>(type: "INTEGER", nullable: false),
                    PaymentBasisPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    PaymentFixedCents = table.Column<long>(type: "INTEGER", nullable: false),
                    PackagingCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ReturnRateBasisPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    TaxationMode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    VatBasisPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    DefaultShippingCarrier = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    CategoryCommissionOverrides = table.Column<string>(type: "TEXT", maxLength: 4096, nullable: false),
                    IsDefault = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsUserModified = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fee_profiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "shipping_tariffs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Carrier = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    MaxWeightGrams = table.Column<int>(type: "INTEGER", nullable: false),
                    MaxLengthCm = table.Column<int>(type: "INTEGER", nullable: true),
                    MaxWidthCm = table.Column<int>(type: "INTEGER", nullable: true),
                    MaxHeightCm = table.Column<int>(type: "INTEGER", nullable: true),
                    PriceCents = table.Column<long>(type: "INTEGER", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    IsUserModified = table.Column<bool>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shipping_tariffs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "watches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SearchTerm = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    ExcludedTerms = table.Column<string>(type: "TEXT", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    ConditionFilter = table.Column<string>(type: "TEXT", nullable: false),
                    TargetMarketplaces = table.Column<string>(type: "TEXT", nullable: false),
                    MinPriceCents = table.Column<long>(type: "INTEGER", nullable: true),
                    MaxPriceCents = table.Column<long>(type: "INTEGER", nullable: true),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    CrawlIntervalMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastCrawlStartedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LastCrawlCompletedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_watches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "watch_groups",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WatchId = table.Column<long>(type: "INTEGER", nullable: false),
                    Label = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Origin = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    MatchRules = table.Column<string>(type: "TEXT", maxLength: 8192, nullable: false),
                    Centroid = table.Column<string>(type: "TEXT", maxLength: 16384, nullable: false),
                    ConfirmedByUser = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsNoise = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsPinned = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsHidden = table.Column<bool>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_watch_groups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_watch_groups_watches_WatchId",
                        column: x => x.WatchId,
                        principalTable: "watches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "products",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WatchGroupId = table.Column<long>(type: "INTEGER", nullable: true),
                    NormalizedTitle = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    Ean = table.Column<string>(type: "TEXT", maxLength: 14, nullable: true),
                    Asin = table.Column<string>(type: "TEXT", maxLength: 10, nullable: true),
                    Isbn = table.Column<string>(type: "TEXT", maxLength: 13, nullable: true),
                    Mpn = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Brand = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Model = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Category = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Attributes = table.Column<string>(type: "TEXT", maxLength: 4096, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_products", x => x.Id);
                    table.ForeignKey(
                        name: "FK_products_watch_groups_WatchGroupId",
                        column: x => x.WatchGroupId,
                        principalTable: "watch_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "listings",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Marketplace = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ExternalId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    WatchId = table.Column<long>(type: "INTEGER", nullable: true),
                    ProductId = table.Column<long>(type: "INTEGER", nullable: true),
                    WatchGroupId = table.Column<long>(type: "INTEGER", nullable: true),
                    GroupConfidence = table.Column<double>(type: "REAL", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    PriceCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ShippingCostCents = table.Column<long>(type: "INTEGER", nullable: true),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    Condition = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ListingType = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    SellerId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    SellerType = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Location = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    PostalCode = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    CountryCode = table.Column<string>(type: "TEXT", maxLength: 2, nullable: true),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ScheduledEndAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    DisappearedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    OutcomeConfidence = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    OutcomeReason = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    RelistedFromListingId = table.Column<long>(type: "INTEGER", nullable: true),
                    BidCount = table.Column<int>(type: "INTEGER", nullable: true),
                    Url = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    RawJson = table.Column<string>(type: "TEXT", maxLength: 65536, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_listings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_listings_listings_RelistedFromListingId",
                        column: x => x.RelistedFromListingId,
                        principalTable: "listings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_listings_products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_listings_watch_groups_WatchGroupId",
                        column: x => x.WatchGroupId,
                        principalTable: "watch_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_listings_watches_WatchId",
                        column: x => x.WatchId,
                        principalTable: "watches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "price_stats",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WatchGroupId = table.Column<long>(type: "INTEGER", nullable: true),
                    ProductId = table.Column<long>(type: "INTEGER", nullable: true),
                    WatchId = table.Column<long>(type: "INTEGER", nullable: true),
                    Marketplace = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    Condition = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    Window = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    SampleKind = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    IncludesShipping = table.Column<bool>(type: "INTEGER", nullable: false),
                    SnapshotDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ComputedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    SampleSize = table.Column<int>(type: "INTEGER", nullable: false),
                    OutliersRemoved = table.Column<int>(type: "INTEGER", nullable: false),
                    CensoredCount = table.Column<int>(type: "INTEGER", nullable: false),
                    MeanCents = table.Column<long>(type: "INTEGER", nullable: false),
                    MedianCents = table.Column<long>(type: "INTEGER", nullable: false),
                    TrimmedMeanCents = table.Column<long>(type: "INTEGER", nullable: false),
                    StdDevCents = table.Column<long>(type: "INTEGER", nullable: false),
                    MinCents = table.Column<long>(type: "INTEGER", nullable: false),
                    MaxCents = table.Column<long>(type: "INTEGER", nullable: false),
                    Percentile05Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    Percentile10Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    Percentile25Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    Percentile75Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    Percentile90Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    Percentile95Cents = table.Column<long>(type: "INTEGER", nullable: false),
                    LowerQuartileMeanCents = table.Column<long>(type: "INTEGER", nullable: false),
                    LowerQuartileMedianCents = table.Column<long>(type: "INTEGER", nullable: false),
                    LowerDecileMeanCents = table.Column<long>(type: "INTEGER", nullable: false),
                    LowerDecileMedianCents = table.Column<long>(type: "INTEGER", nullable: false),
                    SellThrough7Days = table.Column<double>(type: "REAL", nullable: true),
                    SellThrough14Days = table.Column<double>(type: "REAL", nullable: true),
                    SellThrough30Days = table.Column<double>(type: "REAL", nullable: true),
                    MedianTimeToSaleDays = table.Column<double>(type: "REAL", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_price_stats", x => x.Id);
                    table.ForeignKey(
                        name: "FK_price_stats_products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_price_stats_watch_groups_WatchGroupId",
                        column: x => x.WatchGroupId,
                        principalTable: "watch_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_price_stats_watches_WatchId",
                        column: x => x.WatchId,
                        principalTable: "watches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "listing_observations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ListingId = table.Column<long>(type: "INTEGER", nullable: false),
                    ObservedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    WasPresent = table.Column<bool>(type: "INTEGER", nullable: false),
                    ResultPosition = table.Column<int>(type: "INTEGER", nullable: true),
                    PriceCents = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_listing_observations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_listing_observations_listings_ListingId",
                        column: x => x.ListingId,
                        principalTable: "listings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "listing_price_history",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ListingId = table.Column<long>(type: "INTEGER", nullable: false),
                    ObservedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    PriceCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ShippingCostCents = table.Column<long>(type: "INTEGER", nullable: true),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_listing_price_history", x => x.Id);
                    table.ForeignKey(
                        name: "FK_listing_price_history_listings_ListingId",
                        column: x => x.ListingId,
                        principalTable: "listings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "opportunities",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    BuyListingId = table.Column<long>(type: "INTEGER", nullable: false),
                    WatchGroupId = table.Column<long>(type: "INTEGER", nullable: true),
                    ReferenceMarketplace = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ReferenceCondition = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    ReferencePriceStatisticsId = table.Column<long>(type: "INTEGER", nullable: true),
                    Currency = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                    PurchaseCostCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpectedRevenueCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpectedFeesCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpectedTaxCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpectedShippingCents = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpectedProfitCents = table.Column<long>(type: "INTEGER", nullable: false),
                    MarginBasisPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    RoiBasisPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    ExpectedDaysToSell = table.Column<double>(type: "REAL", nullable: true),
                    Score = table.Column<double>(type: "REAL", nullable: false),
                    ReferenceSampleSize = table.Column<int>(type: "INTEGER", nullable: false),
                    ReferenceConfidence = table.Column<double>(type: "REAL", nullable: false),
                    CalculationJson = table.Column<string>(type: "TEXT", maxLength: 16384, nullable: false),
                    IsDiscovery = table.Column<bool>(type: "INTEGER", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    DismissedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    PurchasedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    ResoldAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    ActualPurchasePriceCents = table.Column<long>(type: "INTEGER", nullable: true),
                    ActualSalePriceCents = table.Column<long>(type: "INTEGER", nullable: true),
                    ActualProfitCents = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_opportunities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_opportunities_listings_BuyListingId",
                        column: x => x.BuyListingId,
                        principalTable: "listings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_opportunities_price_stats_ReferencePriceStatisticsId",
                        column: x => x.ReferencePriceStatisticsId,
                        principalTable: "price_stats",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_opportunities_watch_groups_WatchGroupId",
                        column: x => x.WatchGroupId,
                        principalTable: "watch_groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fee_profiles_Marketplace_Name",
                table: "fee_profiles",
                columns: new[] { "Marketplace", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_listing_observations_ListingId_ObservedAt",
                table: "listing_observations",
                columns: new[] { "ListingId", "ObservedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_listing_observations_ObservedAt",
                table: "listing_observations",
                column: "ObservedAt");

            migrationBuilder.CreateIndex(
                name: "IX_listing_price_history_ListingId_ObservedAt",
                table: "listing_price_history",
                columns: new[] { "ListingId", "ObservedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_listings_Marketplace_ExternalId",
                table: "listings",
                columns: new[] { "Marketplace", "ExternalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_listings_Marketplace_Outcome",
                table: "listings",
                columns: new[] { "Marketplace", "Outcome" });

            migrationBuilder.CreateIndex(
                name: "IX_listings_ProductId",
                table: "listings",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_listings_RelistedFromListingId",
                table: "listings",
                column: "RelistedFromListingId");

            migrationBuilder.CreateIndex(
                name: "IX_listings_ScheduledEndAt",
                table: "listings",
                column: "ScheduledEndAt");

            migrationBuilder.CreateIndex(
                name: "IX_listings_WatchGroupId_Condition_LastSeenAt",
                table: "listings",
                columns: new[] { "WatchGroupId", "Condition", "LastSeenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_listings_WatchId_LastSeenAt",
                table: "listings",
                columns: new[] { "WatchId", "LastSeenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_opportunities_BuyListingId",
                table: "opportunities",
                column: "BuyListingId");

            migrationBuilder.CreateIndex(
                name: "IX_opportunities_CreatedAt",
                table: "opportunities",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_opportunities_IsDiscovery_Status_Score",
                table: "opportunities",
                columns: new[] { "IsDiscovery", "Status", "Score" });

            migrationBuilder.CreateIndex(
                name: "IX_opportunities_ReferencePriceStatisticsId",
                table: "opportunities",
                column: "ReferencePriceStatisticsId");

            migrationBuilder.CreateIndex(
                name: "IX_opportunities_WatchGroupId",
                table: "opportunities",
                column: "WatchGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_price_stats_ProductId",
                table: "price_stats",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "ix_price_stats_snapshot",
                table: "price_stats",
                columns: new[] { "WatchGroupId", "ProductId", "WatchId", "Marketplace", "Condition", "Window", "SampleKind", "IncludesShipping", "SnapshotDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_price_stats_WatchGroupId_ComputedAt",
                table: "price_stats",
                columns: new[] { "WatchGroupId", "ComputedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_price_stats_WatchId",
                table: "price_stats",
                column: "WatchId");

            migrationBuilder.CreateIndex(
                name: "IX_products_Asin",
                table: "products",
                column: "Asin");

            migrationBuilder.CreateIndex(
                name: "IX_products_Ean",
                table: "products",
                column: "Ean");

            migrationBuilder.CreateIndex(
                name: "IX_products_Isbn",
                table: "products",
                column: "Isbn");

            migrationBuilder.CreateIndex(
                name: "IX_products_NormalizedTitle",
                table: "products",
                column: "NormalizedTitle");

            migrationBuilder.CreateIndex(
                name: "IX_products_WatchGroupId",
                table: "products",
                column: "WatchGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_shipping_tariffs_Carrier_Name",
                table: "shipping_tariffs",
                columns: new[] { "Carrier", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_shipping_tariffs_MaxWeightGrams",
                table: "shipping_tariffs",
                column: "MaxWeightGrams");

            migrationBuilder.CreateIndex(
                name: "IX_watch_groups_WatchId_IsNoise_SortOrder",
                table: "watch_groups",
                columns: new[] { "WatchId", "IsNoise", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_watch_groups_WatchId_Slug",
                table: "watch_groups",
                columns: new[] { "WatchId", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_watches_IsActive",
                table: "watches",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_watches_SearchTerm",
                table: "watches",
                column: "SearchTerm");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fee_profiles");

            migrationBuilder.DropTable(
                name: "listing_observations");

            migrationBuilder.DropTable(
                name: "listing_price_history");

            migrationBuilder.DropTable(
                name: "opportunities");

            migrationBuilder.DropTable(
                name: "shipping_tariffs");

            migrationBuilder.DropTable(
                name: "listings");

            migrationBuilder.DropTable(
                name: "price_stats");

            migrationBuilder.DropTable(
                name: "products");

            migrationBuilder.DropTable(
                name: "watch_groups");

            migrationBuilder.DropTable(
                name: "watches");
        }
    }
}
