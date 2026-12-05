using SowBroadcast.Core.Overwatch;
using SowBroadcast.Integrations.Obs;

namespace SowBroadcast.Tests;

public sealed class OverwatchSettingsTests
{
    private const string Path = "C:/Users/x/Documents/Overwatch/Settings/Settings_v0.ini";

    [Theory]
    [InlineData("[Render.13]\nBroadcastMarginTop = \"1.000000\"\nFullScreenWindow = \"0\"\n")]
    [InlineData("BroadcastMarginTop=\"1\"\r\n")]
    [InlineData("  broadcastmargintop = 1.0  \n")]
    public void The_setting_at_one_is_ok(string text) =>
        Assert.Equal(BroadcastMarginStatus.Ok, OverwatchSettingsCheck.Evaluate(text, Path).Status);

    [Fact]
    public void Another_value_is_named()
    {
        var check = OverwatchSettingsCheck.Evaluate("[Render.13]\nBroadcastMarginTop = \"0.000000\"\n", Path);
        Assert.Equal(BroadcastMarginStatus.WrongValue, check.Status);
        Assert.True(check.NeedsAttention);
        Assert.Contains("0.000000", check.Message);
        Assert.Contains(OverwatchSettingsCheck.RequiredLine, check.Message);
        Assert.Contains(Path, check.Message);
    }

    [Fact]
    public void The_last_line_counts()
    {
        Assert.Equal(BroadcastMarginStatus.Ok, OverwatchSettingsCheck.Evaluate("BroadcastMarginTop = \"0.5\"\nBroadcastMarginTop = \"1.000000\"\n", Path).Status);
        Assert.Equal(BroadcastMarginStatus.WrongValue, OverwatchSettingsCheck.Evaluate("BroadcastMarginTop = \"1.000000\"\nBroadcastMarginTop = \"0.5\"\n", Path).Status);
    }

    [Fact]
    public void A_file_without_the_setting_says_so_and_a_similar_name_does_not_count()
    {
        var check = OverwatchSettingsCheck.Evaluate("[Render.13]\nBroadcastMarginTopX = \"1.000000\"\nMaterialQuality = \"2\"\n", Path);
        Assert.Equal(BroadcastMarginStatus.Missing, check.Status);
        Assert.True(check.NeedsAttention);
    }

    [Fact]
    public void No_file_means_overwatch_is_not_on_this_computer_and_nothing_is_said()
    {
        var check = OverwatchSettingsCheck.Check(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Settings_v0.ini"));
        Assert.Equal(BroadcastMarginStatus.NoFile, check.Status);
        Assert.False(check.NeedsAttention);
    }

    [Fact]
    public void The_file_is_read_from_disk()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = System.IO.Path.Combine(dir.FullName, "Settings_v0.ini");
            File.WriteAllText(file, "[Render.13]\nBroadcastMarginTop = \"1.000000\"\n");
            Assert.Equal(BroadcastMarginStatus.Ok, OverwatchSettingsCheck.Check(file).Status);
            File.WriteAllText(file, "[Render.13]\nBroadcastMarginTop = \"0.000000\"\n");
            Assert.Equal(BroadcastMarginStatus.WrongValue, OverwatchSettingsCheck.Check(file).Status);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task The_go_live_checklist_shows_the_overwatch_setting_even_without_obs()
    {
        await using var obs = new ObsController(new ObsClient(() => new FakeObsSocket()));
        var wrong = new ChecklistInput(null, new[] { "In Game" }, Array.Empty<string>(), "C:/Replay",
            () => new BroadcastMarginCheck(BroadcastMarginStatus.WrongValue, Path, "0.000000"));
        var row = (await obs.RunChecklistAsync(wrong)).Single(r => r.Title == "Overwatch settings");
        Assert.Equal(CheckLevel.Problem, row.Level);
        Assert.DoesNotContain("\n", row.Detail);

        var noGame = wrong with { Overwatch = () => new BroadcastMarginCheck(BroadcastMarginStatus.NoFile, Path) };
        Assert.DoesNotContain(await obs.RunChecklistAsync(noGame), r => r.Title == "Overwatch settings");
    }
}
