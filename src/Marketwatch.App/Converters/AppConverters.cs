using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Marketwatch.App.Converters;

/// <summary>Formatting helpers for the views. Money is stored in cents and only ever formatted here.</summary>
public static class AppConverters
{
    /// <summary>Cents to a German amount, e.g. 4999 to "49,99 €".</summary>
    public static FuncValueConverter<long?, string> Cents { get; } = new(value =>
        value is null ? "–" : string.Create(CultureInfo.CurrentCulture, $"{value.Value / 100m:N2} €"));

    /// <summary>A fraction between 0 and 1 as a percentage, e.g. 0.42 to "42 %".</summary>
    public static FuncValueConverter<double?, string> Ratio { get; } = new(value =>
        value is null ? "–" : string.Create(CultureInfo.CurrentCulture, $"{value.Value * 100:N0} %"));

    public static FuncValueConverter<decimal, string> Percent { get; } = new(value =>
        string.Create(CultureInfo.CurrentCulture, $"{value:N1} %"));

    public static FuncValueConverter<double?, string> Days { get; } = new(value =>
        value is null ? "–" : string.Create(CultureInfo.CurrentCulture, $"{value.Value:N1} Tage"));

    public static FuncValueConverter<DateTimeOffset?, string> LocalTime { get; } = new(value =>
        value is null ? "–" : value.Value.ToLocalTime().ToString("dd.MM. HH:mm", CultureInfo.CurrentCulture));

    /// <summary>Score colour: green above 70, amber above 40, muted below.</summary>
    public static FuncValueConverter<double, IBrush> ScoreBrush { get; } = new(value => value switch
    {
        >= 70 => new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50)),
        >= 40 => new SolidColorBrush(Color.FromRgb(0xE0, 0xA3, 0x2B)),
        _ => new SolidColorBrush(Color.FromRgb(0x90, 0x90, 0x90)),
    });

    /// <summary>Outcome confidence as plain German, because "medium" alone tells the user nothing.</summary>
    public static FuncValueConverter<Core.Domain.OutcomeConfidence, string> Confidence { get; } = new(value => value switch
    {
        Core.Domain.OutcomeConfidence.High => "sicher",
        Core.Domain.OutcomeConfidence.Medium => "wahrscheinlich",
        _ => "unsicher",
    });

    public static FuncValueConverter<Core.Domain.Outcome, string> OutcomeText { get; } = new(value => value switch
    {
        Core.Domain.Outcome.Sold => "verkauft",
        Core.Domain.Outcome.Unsold => "nicht verkauft",
        Core.Domain.Outcome.Active => "aktiv",
        _ => "unbekannt",
    });

    public static FuncValueConverter<Core.Domain.Condition, string> ConditionText { get; } = new(value => value switch
    {
        Core.Domain.Condition.New => "neu",
        Core.Domain.Condition.LikeNew => "wie neu",
        Core.Domain.Condition.Used => "gebraucht",
        Core.Domain.Condition.Defective => "defekt",
        Core.Domain.Condition.ForParts => "Ersatzteile",
        _ => "k. A.",
    });

    public static FuncValueConverter<bool, bool> Invert { get; } = new(value => !value);

    /// <summary>Tax modes in the wording the user knows them by, not as enum names.</summary>
    public static FuncValueConverter<Core.Domain.TaxationMode, string> TaxationText { get; } = new(value => value switch
    {
        Core.Domain.TaxationMode.SmallBusiness => "Kleinunternehmer (§ 19 UStG)",
        Core.Domain.TaxationMode.Standard => "Regelbesteuerung",
        _ => "Differenzbesteuerung (§ 25a UStG)",
    });
}
