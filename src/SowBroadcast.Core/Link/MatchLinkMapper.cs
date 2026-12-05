using System.Text.RegularExpressions;
using SowBroadcast.Core.Model;

namespace SowBroadcast.Core.Link;

/// <param name="SidesSwapped">SOWDraft's team 1 goes to the Team 2 panel (the user's "Swap sides" switch).</param>
/// <param name="MapNames">The map catalogue the names are resolved against.</param>
/// <param name="LogoPathOf">The local file of a logo address, or null while it has not been downloaded yet.</param>
public sealed record LinkApplyOptions(bool SidesSwapped, IReadOnlyList<string> MapNames, Func<string, string?> LogoPathOf)
{
    /// <summary>Finds a map by its name or an alias of the asset manifest; when null, <see cref="MapNames"/> is searched.</summary>
    public Func<string, string?>? ResolveMap { get; init; }

    /// <summary>Finds a hero by its name or an alias; when null the draft's spelling is used as it is.</summary>
    public Func<string, string?>? ResolveHero { get; init; }
}

/// <param name="State">The state with the linked values filled in.</param>
/// <param name="Received">The last value received per field, to be stored with the link.</param>
/// <param name="Warnings">Things the user should look at (unknown map, more maps than shown...).</param>
/// <param name="LogosToFetch">Logo addresses that are not on disk yet; the caller downloads them and applies again.</param>
public sealed record LinkApplyResult(AppState State, IReadOnlyDictionary<string, string> Received, IReadOnlyList<string> Warnings, IReadOnlyList<string> LogosToFetch);

/// <summary>
/// Fills the Match tab from the selected tournament match and its live draft (CLAUDE.md 8.4): teams (name, abbreviation, colour, logo,
/// players), the score and the map cards. A field is only written when SOWDraft's value for it changed since the last time, so a
/// correction typed by the operator stays until SOWDraft itself changes that value.
/// </summary>
public static class MatchLinkMapper
{
    private static readonly Regex TrailingBestOf = new(@"\s*[–—-]\s*BO\s*\d+\s*$", RegexOptions.IgnoreCase);

    /// <summary>
    /// SOWDraft's status text ends with the series length ("… – Final – BO3"); the scoreboard already says "First to N", so it is left out.
    /// </summary>
    public static string StatusWithoutBestOf(string? text) =>
        string.IsNullOrWhiteSpace(text) ? "" : TrailingBestOf.Replace(text.Trim(), "").Trim();

    private static readonly Regex HexColour = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

    public static LinkApplyResult Apply(AppState state, TournamentSnapshot snapshot, string matchId, LinkApplyOptions options,
        IReadOnlyDictionary<string, string> received)
    {
        var rec = new Dictionary<string, string>(received);
        var warnings = new List<string>();
        var logos = new List<string>();

        var match = snapshot.MatchById(matchId);
        if (match is null)
        {
            warnings.Add("The selected match is no longer in the tournament.");
            return new LinkApplyResult(state, rec, warnings, logos);
        }

        // Writes `value` for `key` when it differs from what was received last time. Returns true when the field should be written.
        // An empty value only counts once something non-empty was received before (so empty rows never wipe manual entries).
        bool Changed(string key, string value, out string? previous)
        {
            var had = rec.TryGetValue(key, out previous);
            rec[key] = value;
            if (had && previous == value) return false;
            return had || value.Length > 0;
        }

        // A hero name as the catalogue spells it (by name or alias); the draft's own spelling when the catalogue does not know it.
        string Hero(string? name) => string.IsNullOrWhiteSpace(name) ? "" : options.ResolveHero?.Invoke(name) ?? name;

        // The hero set for a player: as the catalogue spells it. One the catalogue does not know is left out, with a warning.
        string PlayerHero(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            if (options.ResolveHero is null) return name;
            var resolved = options.ResolveHero(name);
            if (resolved is null) warnings.Add($"Hero \"{name}\" is not in the hero list.");
            return resolved ?? "";
        }

        // SOWDraft slot -> panel.
        string PanelOf(string? slot) => slot switch
        {
            "team1" => options.SidesSwapped ? "t2" : "t1",
            "team2" => options.SidesSwapped ? "t1" : "t2",
            _ => "",
        };

        var team1 = state.Team1;
        var team2 = state.Team2;
        void Put(string panel, Func<Team, Team> change)
        {
            if (panel == "t1") team1 = change(team1);
            else if (panel == "t2") team2 = change(team2);
        }

        foreach (var (slot, source) in new[] { ("team1", snapshot.TeamById(match.Team1Id)), ("team2", snapshot.TeamById(match.Team2Id)) })
        {
            if (source is null) continue;
            var panel = PanelOf(slot);
            var current = panel == "t1" ? team1 : team2;

            if (Changed($"{panel}.name", source.Name, out _)) current = current with { Name = source.Name };

            var abbr = source.Abbr ?? LinkNaming.SuggestAbbreviation(source.Name);
            if (abbr.Length > 0 && Changed($"{panel}.abbr", abbr, out _)) current = current with { Abbr = abbr };

            if (source.Color is { } colour && HexColour.IsMatch(colour) && Changed($"{panel}.color", colour, out _))
                current = current with { ColorHex = colour.ToLowerInvariant() };

            if (source.LogoUrl is { } url)
            {
                if (options.LogoPathOf(url) is { } local)
                {
                    if (Changed($"{panel}.logo", url, out _)) current = current with { LogoPath = local };
                }
                else logos.Add(url);
            }

            var players = current.Players.ToArray();
            var sourcePlayers = LinkNaming.InRoleOrder(source.Players);
            for (var i = 0; i < players.Length; i++)
            {
                var p = players[i];
                var hasSource = i < sourcePlayers.Count;
                var name = hasSource ? LinkNaming.PlayerName(sourcePlayers[i]) : "";
                var role = hasSource ? LinkNaming.RoleOf(sourcePlayers[i].Role) : "";
                var hero = hasSource ? PlayerHero(sourcePlayers[i].Hero) : "";

                if (Changed($"{panel}.p{i}.name", name, out var previousName))
                {
                    // A different player in this row: the hero of the previous one no longer applies.
                    p = p with { Name = name, Hero = previousName is not null && previousName != name ? "" : p.Hero };
                }
                if (Changed($"{panel}.p{i}.role", role, out _)) p = p with { Role = role };
                if (Changed($"{panel}.p{i}.hero", hero, out _)) p = p with { Hero = hero };
                players[i] = p;
            }
            current = current with { Players = players };

            if (panel == "t1") team1 = current; else team2 = current;
        }

        var maps = state.Maps.ToArray();
        if (snapshot.Live is { } live)
        {
            // Match score, per panel.
            Put(PanelOf("team1"), t => Changed($"{PanelOf("team1")}.score", live.Score1.ToString(), out _) ? t with { Score = live.Score1 } : t);
            Put(PanelOf("team2"), t => Changed($"{PanelOf("team2")}.score", live.Score2.ToString(), out _) ? t with { Score = live.Score2 } : t);


            foreach (var lm in live.Maps)
            {
                if (lm.Order < 1 || lm.Order > maps.Length) continue;
                var card = maps[lm.Order - 1];
                var key = $"m{lm.Order}";

                var resolved = options.ResolveMap?.Invoke(lm.Map) ?? LinkNaming.ResolveName(lm.Map, options.MapNames);
                if (resolved is null && lm.Map.Length > 0) warnings.Add($"Map \"{lm.Map}\" is not in the map list.");
                var mapName = resolved ?? lm.Map;
                if (mapName.Length > 0 && Changed($"{key}.map", mapName, out _)) card = card with { Map = mapName };

                var pick = PanelOf(lm.PickedBy) switch { "t1" => Picks.Team1, "t2" => Picks.Team2, _ => Picks.Tba };
                if (Changed($"{key}.pick", pick, out _)) card = card with { Pick = pick };

                // One ban per team per map on the card.
                var ban1 = Hero(lm.Bans.FirstOrDefault(b => PanelOf(b.Team) == "t1")?.Hero);
                var ban2 = Hero(lm.Bans.FirstOrDefault(b => PanelOf(b.Team) == "t2")?.Hero);
                if (Changed($"{key}.t1ban", ban1, out _)) card = card with { T1Ban = ban1 };
                if (Changed($"{key}.t2ban", ban2, out _)) card = card with { T2Ban = ban2 };

                var decided = lm.Status == "decided";
                if (decided && lm.Result is { } result)
                {
                    var (s1, s2) = ScoresOf(result);
                    // Scores are given per SOWDraft slot; the card's T1 is the Team 1 panel.
                    var (t1Score, t2Score) = options.SidesSwapped ? (s2, s1) : (s1, s2);
                    if (Changed($"{key}.t1", t1Score.ToString(), out _)) card = card with { T1 = t1Score };
                    if (Changed($"{key}.t2", t2Score.ToString(), out _)) card = card with { T2 = t2Score };
                }
                var completed = decided ? "1" : "0";
                if (Changed($"{key}.completed", completed, out _)) card = card with { Completed = decided };

                maps[lm.Order - 1] = card;
            }
        }

        // The status line (tournament, stage, group, round, series length) the operator would otherwise type.
        var general = state.General;

        // The format bar's map count follows the length of the series (BO3 -> 3 map cards, so the overlays show as many), like any
        // linked field: written only when it changes on SOWDraft's side, so a count the operator set by hand stays.
        if (SeriesMapCount(match, snapshot.Live) is { } count && Changed("general.maps_count", count.ToString(), out _))
            general = general with { MapsCount = count, FirstTo = count };
        if (snapshot.Live is { } played && played.Maps.Count > general.MapsCount)
            warnings.Add($"The series has {played.Maps.Count} maps but the format bar shows {general.MapsCount}.");
        if (StatusWithoutBestOf(match.StatusText) is { Length: > 0 } status && Changed("general.status", status, out _))
            general = general with { StatusText = status };
        // The short line is just the tournament's name.
        if (!string.IsNullOrWhiteSpace(snapshot.Name) && Changed("general.short_status", snapshot.Name.Trim(), out _))
            general = general with { ShortStatusText = snapshot.Name.Trim() };

        var result2 = StateDerivations.Apply(state with { Team1 = team1, Team2 = team2, Maps = maps, General = general });
        return new LinkApplyResult(result2, rec, warnings, logos.Distinct().ToArray());
    }

    /// <summary>
    /// How many map cards the series needs: its best-of (the match's, else twice the draft's "first to" minus one), and more when
    /// draws have added maps; between 1 and 7. Null when SOWDraft gives no length.
    /// </summary>
    public static int? SeriesMapCount(LinkMatch match, LiveState? live)
    {
        var bestOf = match.BestOf is > 0 ? match.BestOf.Value : live is { MapCount: > 0 } ? live.MapCount * 2 - 1 : 0;
        if (bestOf <= 0) return null;
        return Math.Clamp(Math.Max(bestOf, live?.Maps.Count ?? 0), 1, 7);
    }

    /// <summary>The scores of a finished map: as given; else a win counts 1–0; a draw without scores 0–0.</summary>
    internal static (int, int) ScoresOf(LiveResult result)
    {
        if (result.Team1Score is { } a && result.Team2Score is { } b) return (a, b);
        return result.Winner switch { "team1" => (1, 0), "team2" => (0, 1), _ => (result.Team1Score ?? 0, result.Team2Score ?? 0) };
    }
}
