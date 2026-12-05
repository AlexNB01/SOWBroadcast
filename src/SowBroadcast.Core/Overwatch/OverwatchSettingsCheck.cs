using System.Globalization;
using System.Text.RegularExpressions;

namespace SowBroadcast.Core.Overwatch;

public enum BroadcastMarginStatus
{
    /// <summary>BroadcastMarginTop is 1, as the In Game scene needs.</summary>
    Ok,
    /// <summary>The setting is there with another value.</summary>
    WrongValue,
    /// <summary>The file is there but has no BroadcastMarginTop line.</summary>
    Missing,
    /// <summary>No Overwatch settings file: the game is not played on this computer (nothing to say).</summary>
    NoFile,
    /// <summary>The file could not be read.</summary>
    Unreadable,
}

public sealed record BroadcastMarginCheck(BroadcastMarginStatus Status, string Path, string? Value = null)
{
    /// <summary>Whether the user should be told (the setting is wrong or missing).</summary>
    public bool NeedsAttention => Status is BroadcastMarginStatus.WrongValue or BroadcastMarginStatus.Missing;

    /// <summary>What to tell the user, in words.</summary>
    public string Message => Status switch
    {
        BroadcastMarginStatus.Ok => "BroadcastMarginTop is 1, as the In Game scene needs.",
        BroadcastMarginStatus.WrongValue =>
            $"BroadcastMarginTop is {Value}, but the In Game scene needs 1. Close Overwatch, then set the line\n{OverwatchSettingsCheck.RequiredLine}\nin {Path}.",
        BroadcastMarginStatus.Missing =>
            $"The In Game scene needs the line\n{OverwatchSettingsCheck.RequiredLine}\nin Overwatch's settings file, and it is not there. Close Overwatch, then add it under [Render.13] in {Path}.",
        BroadcastMarginStatus.NoFile => $"Overwatch's settings file was not found ({Path}); Overwatch is not played on this computer.",
        _ => $"Overwatch's settings file could not be read ({Path}).",
    };
}

/// <summary>
/// The In Game scene's scoreboard needs Overwatch's own HUD moved down: BroadcastMarginTop = "1.000000" in
/// Documents\Overwatch\Settings\Settings_v0.ini. This reads the file (never writes it: Overwatch rewrites it when the game closes).
/// </summary>
public static class OverwatchSettingsCheck
{
    public const string RequiredLine = "BroadcastMarginTop = \"1.000000\"";

    private static readonly Regex Line = new(@"^\s*BroadcastMarginTop\s*=\s*""?([^""\r\n]*?)""?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>The settings file of the signed-in user (Documents may be redirected, e.g. to OneDrive; the shell knows where).</summary>
    public static string DefaultPath() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Overwatch", "Settings", "Settings_v0.ini");

    public static BroadcastMarginCheck Check(string? path = null)
    {
        path ??= DefaultPath();
        if (!File.Exists(path)) return new BroadcastMarginCheck(BroadcastMarginStatus.NoFile, path);
        string text;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            text = reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new BroadcastMarginCheck(BroadcastMarginStatus.Unreadable, path);
        }
        return Evaluate(text, path);
    }

    /// <summary>Looks at the text of the settings file (the last BroadcastMarginTop line counts, as the game reads it last).</summary>
    public static BroadcastMarginCheck Evaluate(string text, string path)
    {
        var matches = Line.Matches(text);
        if (matches.Count == 0) return new BroadcastMarginCheck(BroadcastMarginStatus.Missing, path);
        var value = matches[^1].Groups[1].Value.Trim();
        var ok = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && Math.Abs(number - 1) < 1e-6;
        return new BroadcastMarginCheck(ok ? BroadcastMarginStatus.Ok : BroadcastMarginStatus.WrongValue, path, value);
    }
}
