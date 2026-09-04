using System.Text.Json.Nodes;
using FluentAssertions;
using Marketwatch.App.Services;
using Xunit;

namespace Marketwatch.App.Tests;

public sealed class UserSettingsServiceTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(),
        "marketwatch-settings",
        Guid.NewGuid().ToString("N"),
        "appsettings.user.json");

    [Fact]
    public void A_setting_survives_a_restart_and_lands_under_the_marketwatch_section()
    {
        new UserSettingsService(_path).Set("Taxation:Mode", JsonValue.Create("MarginScheme"));

        string json = File.ReadAllText(_path);
        json.Should().Contain("Marketwatch");
        json.Should().Contain("MarginScheme");

        new UserSettingsService(_path).Get<string>("Taxation:Mode").Should().Be("MarginScheme");
    }

    [Fact]
    public void Setup_is_only_marked_as_completed_once_the_wizard_says_so()
    {
        UserSettingsService settings = new(_path);

        settings.IsSetupCompleted.Should().BeFalse();

        settings.MarkSetupCompleted();

        new UserSettingsService(_path).IsSetupCompleted.Should().BeTrue();
    }

    [Fact]
    public void Writing_a_second_value_keeps_the_first_one()
    {
        UserSettingsService settings = new(_path);

        settings.Set("Alerts:DesktopEnabled", JsonValue.Create(true));
        settings.Set("Discovery:Enabled", JsonValue.Create(false));

        settings.Get<bool>("Alerts:DesktopEnabled").Should().BeTrue();
        settings.Get<bool>("Discovery:Enabled").Should().BeFalse();
    }

    [Fact]
    public void A_broken_settings_file_is_ignored_instead_of_stopping_the_application()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, "{ kaputt");

        new UserSettingsService(_path).IsSetupCompleted.Should().BeFalse();
    }

    public void Dispose()
    {
        string? directory = Path.GetDirectoryName(_path);

        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
