using SowBroadcast.Core.Model;

namespace SowBroadcast.Core.Link;

/// <summary>Turns a tournament into the standings and bracket the two tabs show (the legacy app's mapping, CLAUDE.md 8.2).</summary>
public static class TournamentMapper
{
    private static readonly HashSet<string> StandingsFormats = new() { "round_robin", "swiss", "league", "group_stage" };
    private static readonly HashSet<string> BracketFormats = new() { "single_elimination", "double_elimination", "group_stage" };
    private static readonly HashSet<string> BracketKinds = new() { "main", "winners", "losers", "grand_final", "playoff" };

    // ---- standings ---------------------------------------------------------------------------------------

    // "qualified" / "eliminated" for a team of a group (from SOWDraft's advancement list), else "".
    private static string AdvancementOf(TournamentSnapshot snapshot, string? stageId, string? group, string? teamId) =>
        snapshot.Advancement.FirstOrDefault(a => a.TeamId == teamId && a.Group == group && (a.StageId ?? "") == (stageId ?? ""))?.Status ?? "";

    /// <param name="keepDisplayGroup">
    /// The group the operator chose to show in standings.html (<c>__all__</c> or a group key). Kept when the tournament still has it;
    /// otherwise, and on the first link, all groups are shown.
    /// </param>
    public static StandingsSettings Standings(TournamentSnapshot snapshot, Func<string?, string?> logoOf, string? keepDisplayGroup = null)
    {
        var logo = snapshot.Teams.ToDictionary(t => t.Id, t => logoOf(t.LogoUrl));
        var groups = new List<StandingsGroup>();
        var stages = snapshot.Stages.Where(s => StandingsFormats.Contains(s.Format)).ToArray();

        if (stages.Length > 0)
        {
            foreach (var stage in stages)
            {
                var stageMatches = snapshot.Matches.Where(m => m.StageId == stage.Id).ToArray();
                if (stage.Format == "group_stage")
                {
                    var groupMatches = stageMatches.Where(m => m.Bracket == "group").ToArray();
                    foreach (var name in groupMatches.Select(m => m.GroupName).Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderBy(n => n, StringComparer.Ordinal))
                    {
                        groups.Add(new StandingsGroup
                        {
                            Key = $"{stage.Id}_{name}",
                            Name = $"{(string.IsNullOrEmpty(stage.Name) ? "Stage" : stage.Name)} - Group {name}",
                            Rows = StageRows(groupMatches.Where(m => m.GroupName == name).ToArray(), stage, snapshot, logo, name),
                        });
                    }
                }
                else
                {
                    groups.Add(new StandingsGroup
                    {
                        Key = string.IsNullOrEmpty(stage.Id) ? $"stage_{groups.Count + 1}" : stage.Id,
                        Name = string.IsNullOrEmpty(stage.Name) ? "Standings" : stage.Name,
                        Rows = StageRows(stageMatches, stage, snapshot, logo, null),
                    });
                }
            }
        }
        else if (snapshot.Standings is { } server)
        {
            // Not staged: the server's own tiebreak-sorted table.
            var single = server.Count == 1 && server[0].Key == "group_1";
            foreach (var group in server)
            {
                groups.Add(new StandingsGroup
                {
                    Key = group.Key,
                    Name = single ? "Standings" : $"Group {group.Key}",
                    Rows = group.Entries.Select((e, i) => new StandingsRow
                    {
                        TeamName = e.Name,
                        LogoPath = logo.GetValueOrDefault(e.Id),
                        Wins = e.Wins,
                        Losses = e.Losses,
                        MapDiff = e.MapDiff,
                        Points = e.Points,
                        Rank = i + 1,
                        Status = AdvancementOf(snapshot, null, group.Key, e.Id),
                    }).ToArray(),
                });
            }
        }

        var display = groups.Count > 0 ? "__all__" : "";
        if (!string.IsNullOrEmpty(keepDisplayGroup) && (keepDisplayGroup == "__all__" || groups.Any(g => g.Key == keepDisplayGroup)))
            display = keepDisplayGroup;
        var shown = groups.FirstOrDefault(g => g.Key == display) ?? (groups.Count > 0 ? groups[0] : null);

        return new StandingsSettings
        {
            Title = snapshot.Name,
            Subtitle = "",
            Rows = shown?.Rows ?? Array.Empty<StandingsRow>(),
            Groups = groups,
            DisplayGroup = display,
        };
    }

    private sealed class Tally
    {
        public int Played, Wins, Draws, Losses, Sf, Sa, Points;
    }

    /// <summary>
    /// The table of a stage from its matches: a win scores the stage's win points, a drawn finished match (no winner) its draw points
    /// to both, a loss its loss points; ordered by points, then score difference, then score for.
    /// </summary>
    private static IReadOnlyList<StandingsRow> StageRows(IReadOnlyList<LinkMatch> matches, LinkStage stage, TournamentSnapshot snapshot,
        Dictionary<string, string?> logo, string? group)
    {
        var stats = new Dictionary<string, Tally>();
        var order = new List<string>();
        Tally Of(string id)
        {
            if (!stats.TryGetValue(id, out var t)) { stats[id] = t = new Tally(); order.Add(id); }
            return t;
        }

        var playable = matches.Where(m => !string.IsNullOrEmpty(m.Team1Id) && !string.IsNullOrEmpty(m.Team2Id) && m.Status != "bye").ToArray();
        foreach (var m in playable) { Of(m.Team1Id!); Of(m.Team2Id!); }

        foreach (var m in playable.Where(m => m.Status == "completed"))
        {
            var a = Of(m.Team1Id!);
            var b = Of(m.Team2Id!);
            var s1 = m.Score1 ?? 0;
            var s2 = m.Score2 ?? 0;
            a.Played++; b.Played++;
            a.Sf += s1; a.Sa += s2;
            b.Sf += s2; b.Sa += s1;
            if (string.IsNullOrEmpty(m.WinnerTeamId))
            {
                a.Draws++; b.Draws++;
                a.Points += stage.PtsDraw; b.Points += stage.PtsDraw;
            }
            else if (m.WinnerTeamId == m.Team1Id)
            {
                a.Wins++; a.Points += stage.PtsWin; b.Losses++; b.Points += stage.PtsLoss;
            }
            else
            {
                b.Wins++; b.Points += stage.PtsWin; a.Losses++; a.Points += stage.PtsLoss;
            }
        }

        return order
            .OrderByDescending(id => stats[id].Points)
            .ThenByDescending(id => stats[id].Sf - stats[id].Sa)
            .ThenByDescending(id => stats[id].Sf)
            .Select((id, index) =>
            {
                var t = stats[id];
                var team = snapshot.TeamById(id);
                return new StandingsRow
                {
                    TeamName = team?.Name ?? "",
                    Abbr = team?.Abbr ?? "",
                    LogoPath = logo.GetValueOrDefault(id),
                    Wins = t.Wins,
                    Losses = t.Losses,
                    MapDiff = t.Sf - t.Sa,
                    Points = t.Points,
                    Rank = index + 1,
                    Status = AdvancementOf(snapshot, stage.Id, group, id),
                    Played = t.Played,
                    Draws = t.Draws,
                    Sf = t.Sf,
                    Sa = t.Sa,
                };
            }).ToArray();
    }

    // ---- bracket -----------------------------------------------------------------------------------------

    public static BracketSettings Bracket(TournamentSnapshot snapshot, Func<string?, string?> logoOf)
    {
        TeamRef RefOf(string? id)
        {
            var team = snapshot.TeamById(id);
            return new TeamRef { Name = team?.Name ?? "", Abbr = "", LogoPath = team is null ? null : logoOf(team.LogoUrl) };
        }

        var rounds = new List<BracketRound>();
        var stages = snapshot.Stages.Where(s => BracketFormats.Contains(s.Format)).ToArray();

        void AddRounds(IEnumerable<LinkMatch> stageMatches, int? bestOf)
        {
            var boLabel = bestOf is > 0 ? $"BO{bestOf}" : "";
            var inBracket = stageMatches
                .Where(m => BracketKinds.Contains(string.IsNullOrEmpty(m.Bracket) ? "main" : m.Bracket!))
                .ToArray();
            var bySide = inBracket
                .Where(m => m.Status != "bye")
                .GroupBy(m => SideOf(m.Bracket))
                .ToDictionary(g => g.Key, g => g.GroupBy(m => m.Round <= 0 ? 1 : m.Round).ToDictionary(r => r.Key, r => r.ToArray()));
            // Every place of an upper round, byes included: a round whose byes are left out keeps its matches in their places,
            // so the overlay draws them where they are and joins them to the match they really feed.
            // A single elimination bracket (no winners/losers sides) names its rounds as the tournament page does: no "Upper".
            var single = !inBracket.Any(m => m.Bracket is "winners" or "losers" or "grand_final");
            var places = inBracket
                .Where(m => SideOf(m.Bracket) == "upper")
                .GroupBy(m => m.Round <= 0 ? 1 : m.Round)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var side in new[] { "upper", "lower", "grand" }.Where(bySide.ContainsKey))
            {
                var roundMap = bySide[side];
                var maxRound = roundMap.Keys.Max();
                foreach (var roundNo in roundMap.Keys.OrderBy(k => k))
                {
                    var inRound = roundMap[roundNo];
                    var slots = side == "upper" && places.TryGetValue(roundNo, out var all) && all > inRound.Length ? all : 0;
                    var matches = inRound.OrderBy(m => m.MatchNumber).Select(m => new BracketMatch
                    {
                        Id = m.Id,
                        BoLabel = boLabel,
                        Team1 = RefOf(m.Team1Id),
                        Team2 = RefOf(m.Team2Id),
                        Score1 = m.Score1 ?? 0,
                        Score2 = m.Score2 ?? 0,
                        Status = m.Status,   // bracket.html marks a match in progress LIVE
                        ScheduledAt = m.ScheduledAt ?? 0,
                        Slot = slots > 0 ? m.MatchNumber : 0,
                    }).ToArray();
                    rounds.Add(new BracketRound { Name = RoundName(side, roundNo, maxRound, single), Side = side, Slots = slots, Matches = matches });
                }
            }
        }

        if (stages.Length > 0)
        {
            foreach (var stage in stages)
            {
                var stageMatches = snapshot.Matches.Where(m => m.StageId == stage.Id);
                if (stage.Format == "group_stage")
                    stageMatches = stageMatches.Where(m => m.Bracket is "playoff" or "main");
                AddRounds(stageMatches, stage.BestOf ?? snapshot.BestOf);
            }
        }
        else
        {
            // Not staged: matches carry the fixed bracket kinds directly.
            AddRounds(snapshot.Matches, snapshot.BestOf);
        }

        return new BracketSettings
        {
            Title = snapshot.Name,
            Stage = "",
            Rounds = rounds,
            DoubleElimView = "upper",
            Teams = snapshot.Teams.Take(Limits.BracketTeams).Select(t => RefOf(t.Id))
                .Concat(Enumerable.Repeat(new TeamRef(), Limits.BracketTeams)).Take(Limits.BracketTeams).ToArray(),
        };
    }

    private static string SideOf(string? bracket) => bracket switch
    {
        "losers" => "lower",
        "grand_final" => "grand",
        _ => "upper",
    };

    private static string RoundName(string side, int round, int maxRound, bool single)
    {
        if (side == "grand") return "Grand Final";
        // Single elimination, as on the SOWDraft tournament page (bracketRoundName): the last round is the grand final.
        if (single)
            return (maxRound - round) switch
            {
                0 => "Grand Final",
                1 => "Semifinals",
                2 => "Quarterfinals",
                _ => $"Round {round}",
            };
        var prefix = side == "upper" ? "Upper " : side == "lower" ? "Lower " : "";
        return (maxRound - round) switch
        {
            0 => $"{prefix}Final".Trim(),
            1 => $"{prefix}Semifinals".Trim(),
            2 => $"{prefix}Quarterfinals".Trim(),
            _ => $"{prefix}Round {round}".Trim(),
        };
    }
}
