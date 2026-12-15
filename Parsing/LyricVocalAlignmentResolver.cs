using Mystral.Models;

namespace Mystral.Parsing;

/// <summary>
/// Maps vocalist / agent identifiers (Apple Music TTML <c>v1</c>/<c>v2</c>/<c>v1000</c>/<c>v2000</c>,
/// LyricsPlus agent maps, enhanced-LRC voice prefixes, <c>M:</c>/<c>F:</c>/<c>D:</c>, and
/// <c>{1}</c>/<c>{2}</c>/<c>{B}</c>) to left (<see cref="LyricVocalAlignment.Primary"/>) or
/// right (<see cref="LyricVocalAlignment.Secondary"/>) alignment across a track.
/// </summary>
public static class LyricVocalAlignmentResolver
{
    public static IReadOnlyList<LyricVocalAlignment> Resolve(
        IReadOnlyList<string?> lineAgents,
        IReadOnlyDictionary<string, string?>? agentTypes = null)
    {
        if (lineAgents.Count == 0)
        {
            return [];
        }

        var normalizedAgents = new string?[lineAgents.Count];
        var hasExplicitPrimarySolo = false;
        var hasBasePrimaryLine = false;
        var hasNumberedSecondarySolo = false;
        string? firstUnassignedSolo = null;

        for (var i = 0; i < lineAgents.Count; i++)
        {
            var agent = NormalizeAgent(lineAgents[i]);
            normalizedAgents[i] = agent;
            if (agent is null)
            {
                hasBasePrimaryLine = true;
                continue;
            }

            var type = LookupAgentType(agent, agentTypes);
            if (IsGroupAgent(agent, type))
            {
                hasBasePrimaryLine = true;
                continue;
            }

            if (IsOtherAgent(agent, type))
            {
                continue;
            }

            if (IsExplicitPrimarySolo(agent))
            {
                hasExplicitPrimarySolo = true;
                hasBasePrimaryLine = true;
                continue;
            }

            if (IsNumberedSecondarySolo(agent))
            {
                hasNumberedSecondarySolo = true;
            }

            firstUnassignedSolo ??= agent;
        }

        // Only elevate the first soloist to Primary when there is no explicit v1/voice1/1
        // AND we don't already have a group/untagged primary alongside numbered v2+ soloists
        // (e.g., Apple Music tracks where v4 is group/lead and v2/v3 are featured soloists).
        var promoteFirstSoloToPrimary = !hasExplicitPrimarySolo
            && !(hasBasePrimaryLine && hasNumberedSecondarySolo);

        var result = new LyricVocalAlignment[lineAgents.Count];
        var primaryCount = 0;
        for (var i = 0; i < normalizedAgents.Length; i++)
        {
            var agent = normalizedAgents[i];
            var alignment = Classify(agent, agentTypes, promoteFirstSoloToPrimary ? firstUnassignedSolo : null);
            result[i] = alignment;
            if (alignment == LyricVocalAlignment.Primary)
            {
                primaryCount++;
            }
        }

        // Guard against mislabeled tracks where every line would end up right-aligned.
        if (primaryCount == 0)
        {
            Array.Fill(result, LyricVocalAlignment.Primary);
        }

        return result;
    }

    private static LyricVocalAlignment Classify(
        string? agent,
        IReadOnlyDictionary<string, string?>? agentTypes,
        string? promotedPrimarySolo)
    {
        if (agent is null)
        {
            return LyricVocalAlignment.Primary;
        }

        var type = LookupAgentType(agent, agentTypes);
        if (IsGroupAgent(agent, type) || IsExplicitPrimarySolo(agent))
        {
            return LyricVocalAlignment.Primary;
        }

        if (IsOtherAgent(agent, type))
        {
            return LyricVocalAlignment.Secondary;
        }

        if (promotedPrimarySolo is not null
            && string.Equals(agent, promotedPrimarySolo, StringComparison.OrdinalIgnoreCase))
        {
            return LyricVocalAlignment.Primary;
        }

        return LyricVocalAlignment.Secondary;
    }

    private static string? NormalizeAgent(string? raw)
    {
        return string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
    }

    private static string? LookupAgentType(
        string agent,
        IReadOnlyDictionary<string, string?>? agentTypes)
    {
        if (agentTypes is null || agentTypes.Count == 0)
        {
            return null;
        }

        if (agentTypes.TryGetValue(agent, out var direct))
        {
            return direct;
        }

        foreach (var pair in agentTypes)
        {
            if (string.Equals(pair.Key, agent, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    private static bool IsGroupAgent(string agent, string? type)
    {
        if (string.Equals(type, "group", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (agent.Contains('&') || agent.Contains('+'))
        {
            return true;
        }

        return agent.ToLowerInvariant() switch
        {
            "v1000" or "d" or "duet" or "b" or "both" or "all" or "group" or "chorus" => true,
            _ => false
        };
    }

    private static bool IsOtherAgent(string agent, string? type)
    {
        if (string.Equals(type, "other", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(agent, "v2000", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsExplicitPrimarySolo(string agent)
    {
        return agent.ToLowerInvariant() switch
        {
            "v1" or "voice1" or "1" or "p1" or "singer1" or "main" or "lead" => true,
            _ => false
        };
    }

    private static bool IsNumberedSecondarySolo(string agent)
    {
        var lower = agent.ToLowerInvariant();
        if (TryParseSuffixNumber(lower, "v", out var vNum) && vNum >= 2 && vNum < 1000)
        {
            return true;
        }

        if (TryParseSuffixNumber(lower, "voice", out var voiceNum) && voiceNum >= 2)
        {
            return true;
        }

        if (int.TryParse(lower, out var plainNum) && plainNum >= 2)
        {
            return true;
        }

        return false;
    }

    private static bool TryParseSuffixNumber(string value, string prefix, out int number)
    {
        number = 0;
        if (!value.StartsWith(prefix, StringComparison.Ordinal) || value.Length <= prefix.Length)
        {
            return false;
        }

        return int.TryParse(value[prefix.Length..], out number);
    }
}
